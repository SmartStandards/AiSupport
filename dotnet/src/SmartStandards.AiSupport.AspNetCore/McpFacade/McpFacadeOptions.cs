using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace AI.SmartStandards {

  public sealed class McpFacadeOptions {

    private string _EndpointPattern;
    private string _ServerName;
    private string _ServerVersion;
    private bool _EnableHumanReadableIndex;
    private readonly List<McpOperationRegistration> _IncludedOperations;
    private readonly List<string> _IncludedApiGroups;
    private Func<HttpContext, bool> _RequestAuthenticator;
    private bool _EnableBrowserLogin;
    private bool _SkipRequestAuthenticatorForLocalhost;
    private bool _EnableDiagnosticTracing;
    private readonly List<KeyValuePair<string, string>> _SideChannelFieldDescriptions;
    private readonly List<ISkillSource> _SkillSources;
    private readonly List<McpResourceRegistration> _ResourceRegistrations;

    public McpFacadeOptions() {
      _EndpointPattern = "/mcp";
      _ServerName = "SmartStandards.AiSupport";
      _ServerVersion = "0.1.0";
      _EnableHumanReadableIndex = true;
      _IncludedOperations = new List<McpOperationRegistration>();
      _IncludedApiGroups = new List<string>();
      _RequestAuthenticator = null;
      _EnableBrowserLogin = false;
      _SkipRequestAuthenticatorForLocalhost = false;
      _EnableDiagnosticTracing = false;
      _SideChannelFieldDescriptions = new List<KeyValuePair<string, string>>();
      _SkillSources = new List<ISkillSource>();
      _ResourceRegistrations = new List<McpResourceRegistration>();
    }

    /// <summary>
    /// Exposes the skills of the given source via the MCP facade itself (no UJMW routing - the facade is the
    /// publisher, not a proxy): as MCP resources ('skill://&lt;name&gt;/SKILL.md', 'resources/list' + 'resources/read'),
    /// as MCP prompts ('prompts/list' + 'prompts/get') and as overview within the 'instructions' of 'initialize'.
    /// Out of the box: 'AgentSkillsDirectorySource', 'EmbeddedSkillFileSource' and 'DelegateBasedSkillSource'
    /// (incl. an 'IAfsRepository'-compatible overload). Can be called multiple times; on name collisions the
    /// source registered first wins.
    /// </summary>
    /// <returns>The options (for chaining).</returns>
    public McpFacadeOptions ExposeSkills(ISkillSource skillSource) {

      if (skillSource == null) {
        throw new ArgumentNullException(nameof(skillSource));
      }

      _SkillSources.Add(skillSource);

      return this;
    }

    /// <summary>
    /// Returns the registered skill sources in registration order.
    /// </summary>
    public ISkillSource[] GetExposedSkillSources() {
      return _SkillSources.ToArray();
    }

    /// <summary>
    /// Registers a semantic description for a field of the UJMW side channel (the '_' property of the request envelope),
    /// so that the field is explained to the agent in the tool input schema (e.g. 'Tenant.Id').
    /// The side channel always stays fully transparent: unregistered fields are still offered and passed through
    /// unchanged, because neither the host nor the contract author has to know what is tunneled agnostically.
    /// The values only select a scope - whether it may be entered is decided server-side against the access token.
    /// Registering the same field name again replaces its description.
    /// </summary>
    public void AddSideChannelFieldDescription(string fieldName, string description) {
      if (string.IsNullOrWhiteSpace(fieldName)) {
        throw new ArgumentException("The side channel field name must not be empty.", nameof(fieldName));
      }
      if (string.IsNullOrWhiteSpace(description)) {
        throw new ArgumentException("The side channel field description must not be empty.", nameof(description));
      }
      for (int i = 0; i < _SideChannelFieldDescriptions.Count; i++) {
        if (string.Equals(_SideChannelFieldDescriptions[i].Key, fieldName, StringComparison.Ordinal)) {
          _SideChannelFieldDescriptions[i] = new KeyValuePair<string, string>(fieldName, description);
          return;
        }
      }
      _SideChannelFieldDescriptions.Add(new KeyValuePair<string, string>(fieldName, description));
    }

    /// <summary>
    /// Returns the registered side channel field descriptions in registration order.
    /// </summary>
    public KeyValuePair<string, string>[] GetSideChannelFieldDescriptions() {
      return _SideChannelFieldDescriptions.ToArray();
    }

    /// <summary>
    /// Enables metadata-only DevLogger trace events for MCP request, authentication and tool execution phases.
    /// Events use the range 75300-75399 and include correlation, elapsed time and status, but no tokens,
    /// cookies, query strings, request/response bodies or tool arguments. The logging sink must accept Trace.
    /// Default: false.
    /// </summary>
    public bool EnableDiagnosticTracing {
      get {
        return _EnableDiagnosticTracing;
      }
      set {
        _EnableDiagnosticTracing = value;
      }
    }

    /// <summary>
    /// If true, the 'RequestAuthenticator' is NOT executed for requests from a loopback address (localhost),
    /// so that local MCP clients can connect without the OAuth flow (DEVELOPMENT/DIAGNOSTICS).
    /// NOTE: the target authorization of the invoked actions stays active anyway. Do not enable this behind
    /// a reverse proxy running on the same machine, because then every remote request appears as loopback.
    /// Default: false.
    /// </summary>
    public bool SkipRequestAuthenticatorForLocalhost {
      get {
        return _SkipRequestAuthenticatorForLocalhost;
      }
      set {
        _SkipRequestAuthenticatorForLocalhost = value;
      }
    }

    /// <summary>
    /// If true, the human-readable GET variant of the MCP endpoint acts like an MCP client (DEVELOPMENT/DIAGNOSTICS):
    /// '?login' runs the complete OAuth discovery (401 challenge, protected-resource metadata, authorization server
    /// metadata, dynamic client registration) and the authorization code flow with PKCE, receives the authorization
    /// response on the MCP endpoint itself, redeems the code via a real HTTP POST on the token endpoint and stores the
    /// received tokens as HttpOnly cookies (path = MCP endpoint). '?logout' removes the cookies.
    /// The cookies are ONLY evaluated for GET requests - the JSON-RPC POST requests still require a Bearer header.
    /// Every step (including token response format warnings) is shown as diagnostic trace on the page.
    /// Default: false.
    /// </summary>
    public bool EnableBrowserLogin {
      get {
        return _EnableBrowserLogin;
      }
      set {
        _EnableBrowserLogin = value;
      }
    }

    /// <summary>
    /// Optional authentication hook which is executed for every MCP request BEFORE any JSON-RPC processing.
    /// It must return true to continue. If it returns false, it is responsible for having written the
    /// HTTP rejection (e.g. status 401 including a 'WWW-Authenticate' challenge, or 403) and the request ends there.
    /// If null (default), the requirements of the published operations are resolved via AuthTokenHandling (UC-4
    /// 'EndpointAuthResolver') and the request is validated via 'AccessTokenValidator' (inactive, if no token source
    /// is registered or all published operations are anonymous). The target authorization of the invoked actions
    /// stays active anyway.
    /// </summary>
    public Func<HttpContext, bool> RequestAuthenticator {
      get {
        return _RequestAuthenticator;
      }
      set {
        _RequestAuthenticator = value;
      }
    }

    /// <summary>
    /// If true, a GET request on the MCP endpoint (without 'Accept: text/event-stream') returns a human-readable
    /// HTML table of all offered tools. SSE stream requests are always answered with 405 (as allowed by the MCP spec).
    /// </summary>
    public bool EnableHumanReadableIndex {
      get {
        return _EnableHumanReadableIndex;
      }
      set {
        _EnableHumanReadableIndex = value;
      }
    }

    public string EndpointPattern {
      get {
        return _EndpointPattern;
      }
      set {
        if (string.IsNullOrWhiteSpace(value)) {
          throw new ArgumentException("The MCP endpoint pattern must not be empty.", nameof(value));
        }
        _EndpointPattern = value;
      }
    }

    public string ServerName {
      get {
        return _ServerName;
      }
      set {
        if (string.IsNullOrWhiteSpace(value)) {
          throw new ArgumentException("The MCP server name must not be empty.", nameof(value));
        }
        _ServerName = value;
      }
    }

    public string ServerVersion {
      get {
        return _ServerVersion;
      }
      set {
        if (string.IsNullOrWhiteSpace(value)) {
          throw new ArgumentException("The MCP server version must not be empty.", nameof(value));
        }
        _ServerVersion = value;
      }
    }

    public void IncludeOperation(string toolName, string httpMethod, string relativePath) {
      this.IncludeOperation(toolName, httpMethod, relativePath, null);
    }

    public void IncludeOperation(string toolName, string httpMethod, string relativePath, string description) {
      McpOperationRegistration registration = new McpOperationRegistration(toolName, httpMethod, relativePath, description);
      _IncludedOperations.Add(registration);
    }

    public McpOperationRegistration[] GetIncludedOperations() {
      return _IncludedOperations.ToArray();
    }

    /// <summary>
    /// Publishes every API operation of the given ApiExplorer group (e.g. the 'ApiGroupName' of a UJMW controller
    /// or the [ApiExplorerSettings(GroupName = ...)] of a regular controller) as MCP tool.
    /// Tool names are derived deterministically from the relative path; collisions are rejected at catalog build time.
    /// </summary>
    public void IncludeOperationsFromApiGroup(string apiGroupName) {
      if (string.IsNullOrWhiteSpace(apiGroupName)) {
        throw new ArgumentException("The API group name must not be empty.", nameof(apiGroupName));
      }
      _IncludedApiGroups.Add(apiGroupName);
    }

    /// <summary>
    /// Returns the names of all API groups whose operations are published.
    /// </summary>
    public string[] GetIncludedApiGroups() {
      return _IncludedApiGroups.ToArray();
    }

    /// <summary>
    /// Exposes an operation of a service interface as MCP resource (or resource template, if the lambda has external
    /// parameters), e.g. 'options.Resource((IDocumentService x, int id) =&gt; x.GetDocument(id));'.
    /// The first lambda parameter is the service interface (never published), all further parameters form the URI
    /// parameters ('mcp://resources/&lt;route-namespace&gt;/&lt;name&gt;{?p1,p2}'). The body must be a single call on the
    /// service parameter; its arguments may contain constants, helper calls and DTO constructions.
    /// The selected operation must be included into the facade (IncludeOperation / IncludeOperationsFromApiGroup)
    /// and is executed through the regular ASP.NET Core / UJMW pipeline. The resource name is the CLR method name and
    /// the original tool is removed.
    /// </summary>
    /// <param name="expression">The typed lambda selecting and adapting the service operation.</param>
    public void Resource(LambdaExpression expression) {
      this.AddResource(expression, null, false);
    }

    /// <summary>
    /// Exposes an operation of a service interface as MCP resource (or resource template) with an explicit resource name
    /// (see the other overload for the lambda semantics).
    /// </summary>
    /// <param name="expression">The typed lambda selecting and adapting the service operation.</param>
    /// <param name="name">The resource name (also the last URI path segment).</param>
    /// <param name="keepAlsoAsTool">True to retain the original tool unchanged (default: the tool is removed).</param>
    public void Resource(LambdaExpression expression, string name, bool keepAlsoAsTool = false) {
      if (string.IsNullOrWhiteSpace(name)) {
        throw new ArgumentException("The MCP resource name must not be empty.", nameof(name));
      }
      this.AddResource(expression, name, keepAlsoAsTool);
    }

    /// <summary>
    /// Validates the shape of the resource lambda (without evaluating it) and stores the registration.
    /// </summary>
    private void AddResource(LambdaExpression expression, string name, bool keepAlsoAsTool) {
      McpResourceRegistration registration = McpResourceExpressionAnalyzer.Analyze(expression, name, keepAlsoAsTool);
      _ResourceRegistrations.Add(registration);
    }

    /// <summary>
    /// Returns the resource registrations in registration order.
    /// </summary>
    internal McpResourceRegistration[] GetResourceRegistrations() {
      return _ResourceRegistrations.ToArray();
    }

  }

  public sealed class McpOperationRegistration {

    private readonly string _ToolName;
    private readonly string _HttpMethod;
    private readonly string _RelativePath;
    private readonly string _Description;

    public McpOperationRegistration(string toolName, string httpMethod, string relativePath, string description) {
      if (string.IsNullOrWhiteSpace(toolName)) {
        throw new ArgumentException("The MCP tool name must not be empty.", nameof(toolName));
      }
      if (string.IsNullOrWhiteSpace(httpMethod)) {
        throw new ArgumentException("The HTTP method must not be empty.", nameof(httpMethod));
      }
      if (string.IsNullOrWhiteSpace(relativePath)) {
        throw new ArgumentException("The relative path must not be empty.", nameof(relativePath));
      }
      _ToolName = toolName;
      _HttpMethod = httpMethod.ToUpperInvariant();
      _RelativePath = NormalizeRelativePath(relativePath);
      _Description = description;
    }

    public string ToolName {
      get {
        return _ToolName;
      }
    }

    public string HttpMethod {
      get {
        return _HttpMethod;
      }
    }

    public string RelativePath {
      get {
        return _RelativePath;
      }
    }

    public string Description {
      get {
        return _Description;
      }
    }

    private static string NormalizeRelativePath(string relativePath) {
      string normalized = relativePath.Trim();
      if (normalized.StartsWith("/", StringComparison.Ordinal)) {
        normalized = normalized.Substring(1);
      }
      return normalized;
    }

  }

}
