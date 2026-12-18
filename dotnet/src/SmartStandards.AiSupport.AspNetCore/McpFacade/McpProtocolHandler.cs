using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace AI.SmartStandards {

  internal sealed class McpProtocolHandler {

    private const string JsonRpcVersion = "2.0";
    private const string DefaultProtocolVersion = "2025-11-25";

    private readonly IOptions<McpFacadeOptions> _Options;
    private readonly McpToolCatalog _ToolCatalog;
    private readonly McpToolInvoker _ToolInvoker;
    private readonly McpSkillCatalog _SkillCatalog;

    public McpProtocolHandler(
      IOptions<McpFacadeOptions> options, McpToolCatalog toolCatalog, McpToolInvoker toolInvoker, McpSkillCatalog skillCatalog
    ) {
      _Options = options;
      _ToolCatalog = toolCatalog;
      _ToolInvoker = toolInvoker;
      _SkillCatalog = skillCatalog;
    }

    public async Task HandleAsync(HttpContext context) {
      JObject request;
      McpDiagnosticTrace.Write(context, 2097980883290334320L, MyLogEventKind.McpRequestBodyReading);
      try {
        request = await this.ReadRequestAsync(context).ConfigureAwait(false);
        McpDiagnosticTrace.Write(context, 2097980883290734594L, MyLogEventKind.McpRequestBodyRead);
      }
      catch (Exception ex) {
        McpDiagnosticTrace.Write(context, 2097980883291225216L, MyLogEventKind.McpProtocolFailure,
          "category=parse; exceptionType=" + ex.GetType().Name);
        JObject parseError = this.CreateErrorResponse(null, -32700, "Invalid JSON-RPC request: " + ex.Message);
        await this.WriteJsonAsync(context, StatusCodes.Status400BadRequest, parseError).ConfigureAwait(false);
        return;
      }

      JToken id = request["id"];
      if (id == null) {
        context.Response.StatusCode = StatusCodes.Status202Accepted;
        McpDiagnosticTrace.Write(context, 2097980883291613178L, MyLogEventKind.McpNotificationAccepted);
        return;
      }

      string method = request.Value<string>("method");
      if (string.IsNullOrWhiteSpace(method)) {
        McpDiagnosticTrace.Write(context, 2097980883292461984L, MyLogEventKind.McpProtocolFailure,
          "category=missing-method");
        JObject methodError = this.CreateErrorResponse(id, -32600, "JSON-RPC method is missing.");
        await this.WriteJsonAsync(context, StatusCodes.Status400BadRequest, methodError).ConfigureAwait(false);
        return;
      }

      try {
        JObject response = await this.DispatchAsync(context, id, method, request["params"] as JObject).ConfigureAwait(false);
        await this.WriteJsonAsync(context, StatusCodes.Status200OK, response).ConfigureAwait(false);
      }
      catch (McpAuthenticationRequiredException ex) {
        McpDiagnosticTrace.Write(context, 2097980883293126188L, MyLogEventKind.McpProtocolFailure,
          "category=target-authentication");
        //real HTTP 401 + challenge, so that MCP clients start (or refresh) the OAuth flow
        McpAuthenticationGate.WriteRejection(context, StatusCodes.Status401Unauthorized, ex.ChallengeHeaders);
      }
      catch (Exception ex) {
        McpDiagnosticTrace.Write(context, 2097980883293295728L, MyLogEventKind.McpProtocolFailure,
          "category=dispatch; exceptionType=" + ex.GetType().Name);
        JObject errorResponse = this.CreateErrorResponse(id, -32603, ex.Message);
        await this.WriteJsonAsync(context, StatusCodes.Status500InternalServerError, errorResponse).ConfigureAwait(false);
      }
    }

    private async Task<JObject> DispatchAsync(HttpContext context, JToken id, string method, JObject parameters) {
      string diagnosticMethod = "unsupported";
      if (IsKnownMethod(method)) {
        diagnosticMethod = method;
      }
      McpDiagnosticTrace.Write(context, 2097980883294147268L, MyLogEventKind.McpProtocolDispatch,
        "method=" + diagnosticMethod);
      if (string.Equals(method, "initialize", StringComparison.Ordinal)) {
        return this.CreateInitializeResponse(id, parameters);
      }
      if (string.Equals(method, "ping", StringComparison.Ordinal)) {
        return this.CreateSuccessResponse(id, new JObject());
      }
      if (string.Equals(method, "tools/list", StringComparison.Ordinal)) {
        return this.CreateToolsListResponse(id);
      }
      if (string.Equals(method, "tools/call", StringComparison.Ordinal)) {
        return await this.CreateToolsCallResponseAsync(context, id, parameters).ConfigureAwait(false);
      }
      if (string.Equals(method, "resources/list", StringComparison.Ordinal)) {
        return this.CreateResourcesListResponse(id);
      }
      if (string.Equals(method, "resources/templates/list", StringComparison.Ordinal)) {
        return this.CreateResourceTemplatesListResponse(id);
      }
      if (string.Equals(method, "resources/read", StringComparison.Ordinal)) {
        return await this.CreateResourcesReadResponseAsync(context, id, parameters).ConfigureAwait(false);
      }
      if (string.Equals(method, "prompts/list", StringComparison.Ordinal)) {
        return this.CreatePromptsListResponse(id);
      }
      if (string.Equals(method, "prompts/get", StringComparison.Ordinal)) {
        return this.CreatePromptsGetResponse(id, parameters);
      }

      return this.CreateErrorResponse(id, -32601, "Unsupported MCP method '" + method + "'.");
    }

    /// <summary>
    /// True for the methods handled by this facade (only those are written to the diagnostic trace).
    /// </summary>
    private static bool IsKnownMethod(string method) {

      string[] knownMethods = new string[] {
        "initialize", "ping", "tools/list", "tools/call", "resources/list", "resources/templates/list",
        "resources/read", "prompts/list", "prompts/get"
      };

      foreach (string knownMethod in knownMethods) {
        if (string.Equals(method, knownMethod, StringComparison.Ordinal)) {
          return true;
        }
      }

      return false;
    }

    private JObject CreateInitializeResponse(JToken id, JObject parameters) {
      string protocolVersion = DefaultProtocolVersion;
      if (parameters != null && !string.IsNullOrWhiteSpace(parameters.Value<string>("protocolVersion"))) {
        protocolVersion = parameters.Value<string>("protocolVersion");
      }

      JObject capabilities = new JObject(
        new JProperty("tools", new JObject(new JProperty("listChanged", false)))
      );

      McpSkillDescriptor[] skills = null;

      if (_SkillCatalog.HasSkillSources || this.HasDeclaredResources()) {
        capabilities["resources"] = new JObject(new JProperty("subscribe", false), new JProperty("listChanged", false));
      }
      if (_SkillCatalog.HasSkillSources) {
        capabilities["prompts"] = new JObject(new JProperty("listChanged", false));
        skills = _SkillCatalog.GetSkills();
      }

      JObject result = new JObject();
      result["protocolVersion"] = protocolVersion;
      result["capabilities"] = capabilities;
      result["serverInfo"] = new JObject(
        new JProperty("name", _Options.Value.ServerName),
        new JProperty("version", _Options.Value.ServerVersion)
      );

      if (skills != null && skills.Length > 0) {
        result["instructions"] = BuildSkillInstructions(skills);
      }

      return this.CreateSuccessResponse(id, result);
    }

    /// <summary>
    /// Builds the server instructions which announce the exposed skills (name + description, like Agent Skills
    /// are announced to an agent), so that the agent loads a skill only when it is relevant.
    /// </summary>
    internal static string BuildSkillInstructions(McpSkillDescriptor[] skills) {

      StringBuilder instructions = new StringBuilder();
      instructions.Append("This server provides ").Append(skills.Length).Append(" skill(s) (Agent Skills format). ");
      instructions.Append("Before working on a task matching a skill description, load the complete skill by reading the MCP resource ");
      instructions.Append("'").Append(McpSkillCatalog.ResourceUriScheme).Append("<name>").Append(McpSkillCatalog.ResourceUriSuffix).Append("' ");
      instructions.Append("(resources/read) or via the MCP prompt with the same name (prompts/get).\n\nAvailable skills:\n");

      foreach (McpSkillDescriptor skill in skills) {
        instructions.Append("- ").Append(skill.Name);
        if (!string.IsNullOrWhiteSpace(skill.Description)) {
          instructions.Append(": ").Append(skill.Description);
        }
        instructions.Append('\n');
      }

      return instructions.ToString().TrimEnd('\n');
    }

    private JObject CreateResourcesListResponse(JToken id) {

      JArray resources = new JArray();

      foreach (McpSkillDescriptor skill in _SkillCatalog.GetSkills()) {
        JObject resource = new JObject();
        resource["uri"] = skill.ResourceUri;
        resource["name"] = skill.Name;
        resource["title"] = "Skill: " + skill.Name;
        resource["description"] = skill.Description;
        resource["mimeType"] = McpSkillCatalog.SkillMimeType;
        resources.Add(resource);
      }

      foreach (McpResourceDefinition declaredResource in this.GetDeclaredResources()) {
        if (declaredResource.IsTemplate) {
          continue;
        }
        JObject resource = new JObject();
        resource["uri"] = declaredResource.UriBase;
        resource["name"] = declaredResource.Name;
        resource["description"] = declaredResource.Description;
        resource["mimeType"] = declaredResource.MimeType;
        resources.Add(resource);
      }

      JObject result = new JObject();
      result["resources"] = resources;
      return this.CreateSuccessResponse(id, result);
    }

    private JObject CreateResourceTemplatesListResponse(JToken id) {

      JArray templates = new JArray();

      foreach (McpResourceDefinition declaredResource in this.GetDeclaredResources()) {
        if (!declaredResource.IsTemplate) {
          continue;
        }
        JObject template = new JObject();
        template["uriTemplate"] = declaredResource.UriTemplate;
        template["name"] = declaredResource.Name;
        template["description"] = declaredResource.Description;
        template["mimeType"] = declaredResource.MimeType;
        templates.Add(template);
      }

      JObject result = new JObject();
      result["resourceTemplates"] = templates;
      return this.CreateSuccessResponse(id, result);
    }

    /// <summary>
    /// True if resources are declared via 'McpFacadeOptions.Resource(...)' (evaluated on the options, so that the
    /// catalog is not built during 'initialize').
    /// </summary>
    private bool HasDeclaredResources() {
      return _Options.Value.GetResourceRegistrations().Length > 0;
    }

    private McpResourceDefinition[] GetDeclaredResources() {
      if (!this.HasDeclaredResources()) {
        return new McpResourceDefinition[0];
      }
      return _ToolCatalog.GetResources();
    }

    private async Task<JObject> CreateResourcesReadResponseAsync(HttpContext context, JToken id, JObject parameters) {

      string uri = null;
      if (parameters != null) {
        uri = parameters.Value<string>("uri");
      }
      if (string.IsNullOrWhiteSpace(uri)) {
        return this.CreateErrorResponse(id, -32602, "resources/read parameter 'uri' is missing.");
      }

      string skillName;
      if (McpSkillCatalog.TryParseResourceUri(uri, out skillName)) {
        return this.CreateSkillReadResponse(id, uri, _SkillCatalog.GetSkill(skillName));
      }

      if (uri.Length > McpResourceUriCodec.MaxUriLength) {
        return this.CreateErrorResponse(id, McpResourceReadException.InvalidParams, "The resource URI exceeds the maximum length.");
      }

      string uriBase;
      string query;
      McpResourceDefinition declaredResource = null;
      if (McpResourceUriCodec.TrySplitUri(uri, out uriBase, out query) && this.HasDeclaredResources()) {
        declaredResource = _ToolCatalog.FindResource(uriBase);
      }
      if (declaredResource == null) {
        //-32002 = 'Resource not found' (MCP specification); the URI is not echoed, because it may contain data
        return this.CreateErrorResponse(id, McpResourceReadException.ResourceNotFound, "Resource not found.");
      }

      McpDiagnosticTrace.Write(context, 2097980883303015873L, MyLogEventKind.McpResourceResolved,
        "resource=" + declaredResource.Name);

      JObject resourceContent;
      try {
        resourceContent = await _ToolInvoker.ReadResourceAsync(context, declaredResource, uri, query).ConfigureAwait(false);
      }
      catch (McpResourceReadException ex) {
        return this.CreateErrorResponse(id, ex.Code, ex.Message);
      }

      JObject result = new JObject();
      result["contents"] = new JArray(resourceContent);
      return this.CreateSuccessResponse(id, result);
    }

    private JObject CreateSkillReadResponse(JToken id, string uri, McpSkillDescriptor skill) {

      string content = _SkillCatalog.GetSkillContent(skill);
      if (content == null) {
        //-32002 = 'Resource not found' (MCP specification)
        return this.CreateErrorResponse(id, -32002, "Resource not found: '" + uri + "'.");
      }

      JObject resourceContent = new JObject();
      resourceContent["uri"] = skill.ResourceUri;
      resourceContent["mimeType"] = McpSkillCatalog.SkillMimeType;
      resourceContent["text"] = content;

      JObject result = new JObject();
      result["contents"] = new JArray(resourceContent);
      return this.CreateSuccessResponse(id, result);
    }

    private JObject CreatePromptsListResponse(JToken id) {

      JArray prompts = new JArray();

      foreach (McpSkillDescriptor skill in _SkillCatalog.GetSkills()) {
        JObject prompt = new JObject();
        prompt["name"] = skill.Name;
        prompt["title"] = "Skill: " + skill.Name;
        prompt["description"] = skill.Description;
        prompt["arguments"] = new JArray();
        prompts.Add(prompt);
      }

      JObject result = new JObject();
      result["prompts"] = prompts;
      return this.CreateSuccessResponse(id, result);
    }

    private JObject CreatePromptsGetResponse(JToken id, JObject parameters) {

      string promptName = null;
      if (parameters != null) {
        promptName = parameters.Value<string>("name");
      }
      if (string.IsNullOrWhiteSpace(promptName)) {
        return this.CreateErrorResponse(id, -32602, "prompts/get parameter 'name' is missing.");
      }

      McpSkillDescriptor skill = _SkillCatalog.GetSkill(promptName);
      string content = _SkillCatalog.GetSkillContent(skill);
      if (content == null) {
        return this.CreateErrorResponse(id, -32602, "Unknown MCP prompt '" + promptName + "'.");
      }

      JObject message = new JObject();
      message["role"] = "user";
      message["content"] = new JObject(
        new JProperty("type", "text"),
        new JProperty("text", content)
      );

      JObject result = new JObject();
      result["description"] = skill.Description;
      result["messages"] = new JArray(message);
      return this.CreateSuccessResponse(id, result);
    }

    private JObject CreateToolsListResponse(JToken id) {
      JArray tools = new JArray();
      McpToolDefinition[] definitions = _ToolCatalog.GetTools();
      foreach (McpToolDefinition definition in definitions) {
        JObject tool = new JObject();
        tool["name"] = definition.Name;
        tool["description"] = definition.Description;
        tool["inputSchema"] = definition.InputSchema;
        tools.Add(tool);
      }

      JObject result = new JObject();
      result["tools"] = tools;
      return this.CreateSuccessResponse(id, result);
    }

    private async Task<JObject> CreateToolsCallResponseAsync(HttpContext context, JToken id, JObject parameters) {
      if (parameters == null) {
        return this.CreateErrorResponse(id, -32602, "tools/call parameters are missing.");
      }

      string toolName = parameters.Value<string>("name");
      if (string.IsNullOrWhiteSpace(toolName)) {
        return this.CreateErrorResponse(id, -32602, "tools/call parameter 'name' is missing.");
      }

      JObject arguments = parameters["arguments"] as JObject;
      if (arguments == null) {
        arguments = new JObject();
      }

      McpToolDefinition tool = _ToolCatalog.GetTool(toolName);
      if (tool == null) {
        return this.CreateErrorResponse(id, -32602, "Unknown MCP tool '" + toolName + "'.");
      }

      McpDiagnosticTrace.Write(context, 2097980883294570950L, MyLogEventKind.McpToolResolved,
        "tool=" + tool.Name);
      McpToolCallResult callResult = await _ToolInvoker.InvokeAsync(context, tool, arguments).ConfigureAwait(false);

      JObject result = new JObject();
      result["content"] = new JArray(
        new JObject(
          new JProperty("type", "text"),
          new JProperty("text", callResult.Text)
        )
      );
      result["structuredContent"] = callResult.StructuredContent;
      result["isError"] = callResult.IsError;
      return this.CreateSuccessResponse(id, result);
    }

    private async Task<JObject> ReadRequestAsync(HttpContext context) {
      using (StreamReader reader = new StreamReader(context.Request.Body, Encoding.UTF8, true, 1024, true)) {
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body)) {
          throw new InvalidOperationException("The request body is empty.");
        }
        JToken token = JToken.Parse(body);
        JObject request = token as JObject;
        if (request == null) {
          throw new InvalidOperationException("The request body must be a JSON object.");
        }
        return request;
      }
    }

    private JObject CreateSuccessResponse(JToken id, JObject result) {
      JObject response = new JObject();
      response["jsonrpc"] = JsonRpcVersion;
      response["id"] = id.DeepClone();
      response["result"] = result;
      return response;
    }

    private JObject CreateErrorResponse(JToken id, int code, string message) {
      JObject error = new JObject();
      error["code"] = code;
      error["message"] = message;

      JObject response = new JObject();
      response["jsonrpc"] = JsonRpcVersion;
      if (id == null) {
        response["id"] = null;
      }
      else {
        response["id"] = id.DeepClone();
      }
      response["error"] = error;
      return response;
    }

    private async Task WriteJsonAsync(HttpContext context, int statusCode, JObject response) {
      context.Response.StatusCode = statusCode;
      context.Response.ContentType = "application/json";
      McpDiagnosticTrace.Write(context, 2097980883295056931L, MyLogEventKind.McpResponseWriting);
      string json = response.ToString(Formatting.None);
      await context.Response.WriteAsync(json).ConfigureAwait(false);
      McpDiagnosticTrace.Write(context, 2097980883295481295L, MyLogEventKind.McpResponseWritten);
    }

  }

  /// <summary>
  /// Thrown if an invoked target action answered with HTTP 401: the MCP request is then rejected with a real
  /// HTTP 401 (incl. the challenge headers of the target), instead of an MCP 'isError' result.
  /// </summary>
  internal sealed class McpAuthenticationRequiredException : Exception {

    private readonly KeyValuePair<string, string>[] _ChallengeHeaders;

    public McpAuthenticationRequiredException(KeyValuePair<string, string>[] challengeHeaders)
      : base("The target operation requires authentication.") {
      _ChallengeHeaders = challengeHeaders;
    }

    public KeyValuePair<string, string>[] ChallengeHeaders {
      get {
        return _ChallengeHeaders;
      }
    }

  }

  internal sealed class McpToolCallResult {

    private readonly bool _IsError;
    private readonly string _Text;
    private readonly JToken _StructuredContent;

    public McpToolCallResult(bool isError, string text, JToken structuredContent) {
      _IsError = isError;
      _Text = text;
      _StructuredContent = structuredContent;
    }

    public bool IsError {
      get {
        return _IsError;
      }
    }

    public string Text {
      get {
        return _Text;
      }
    }

    public JToken StructuredContent {
      get {
        return _StructuredContent;
      }
    }

  }

}
