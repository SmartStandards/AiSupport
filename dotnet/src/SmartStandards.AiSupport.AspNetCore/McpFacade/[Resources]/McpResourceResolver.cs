using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Web.UJMW;

namespace AI.SmartStandards {

  /// <summary>
  /// Maps resource registrations to the API actions included into the MCP facade (exact interface method identity,
  /// never by bare method name) and determines which original tools are suppressed.
  /// Supported targets: UJMW dynamic controllers (contract = generic argument of 'DynamicControllerBase&lt;T&gt;',
  /// action name = UJMW name of the contract method) and hand-written controllers implementing the interface
  /// (resolved via the interface map, therefore also overload-safe).
  /// </summary>
  internal sealed class McpResourceResolver {

    private readonly McpDocumentationProvider _DocumentationProvider;

    public McpResourceResolver(McpDocumentationProvider documentationProvider) {
      _DocumentationProvider = documentationProvider;
    }

    /// <summary>
    /// Resolves all registrations against the candidate operations (all operations included into the facade).
    /// </summary>
    /// <param name="registrations">The resource registrations (registration order).</param>
    /// <param name="candidates">The included API operations.</param>
    /// <param name="suppressedTools">Receives the operations whose original tool must not be published.</param>
    /// <returns>The resolved resources (registration order).</returns>
    public McpResourceDefinition[] Resolve(McpResourceRegistration[] registrations, ApiDescription[] candidates, out HashSet<ApiDescription> suppressedTools) {

      List<McpResourceDefinition> resources = new List<McpResourceDefinition>();
      Dictionary<string, McpResourceDefinition> resourcesByUri = new Dictionary<string, McpResourceDefinition>(StringComparer.OrdinalIgnoreCase);
      Dictionary<ApiDescription, bool> keepToolByTarget = new Dictionary<ApiDescription, bool>();

      foreach (McpResourceRegistration registration in registrations) {

        bool isUjmw;
        ApiDescription target = this.FindTarget(registration, candidates, out isUjmw);
        McpResourceDefinition resource = this.CreateDefinition(registration, target, isUjmw);

        McpResourceDefinition existing;
        if (resourcesByUri.TryGetValue(resource.UriBase, out existing)) {
          throw new InvalidOperationException(
            "The MCP resources '" + existing.Name + "' and '" + resource.Name + "' have the same URI '" + resource.UriBase + "'. Register one of them with a different name."
          );
        }
        resourcesByUri.Add(resource.UriBase, resource);
        resources.Add(resource);

        //the original tool is retained if ANY resource on this action explicitly requests it
        bool keepTool;
        if (!keepToolByTarget.TryGetValue(target, out keepTool)) {
          keepTool = false;
        }
        keepToolByTarget[target] = keepTool || registration.KeepAlsoAsTool;
      }

      suppressedTools = new HashSet<ApiDescription>();
      foreach (KeyValuePair<ApiDescription, bool> entry in keepToolByTarget) {
        if (!entry.Value) {
          suppressedTools.Add(entry.Key);
        }
      }

      return resources.ToArray();
    }

    /// <summary>
    /// Finds the single included operation which executes the selected contract method.
    /// </summary>
    private ApiDescription FindTarget(McpResourceRegistration registration, ApiDescription[] candidates, out bool isUjmw) {

      MethodInfo method = registration.ContractMethod;
      List<ApiDescription> matches = new List<ApiDescription>();
      List<bool> matchIsUjmw = new List<bool>();

      foreach (ApiDescription candidate in candidates) {

        ControllerActionDescriptor action = candidate.ActionDescriptor as ControllerActionDescriptor;
        if (action == null) {
          continue;
        }

        Type controllerType = action.ControllerTypeInfo.AsType();
        Type contractType = GetUjmwContractType(controllerType);

        if (contractType != null) {
          if (this.IsUjmwActionFor(action, candidate, contractType, method)) {
            matches.Add(candidate);
            matchIsUjmw.Add(true);
          }
        }
        else if (IsImplementingAction(action, controllerType, method)) {
          matches.Add(candidate);
          matchIsUjmw.Add(false);
        }
      }

      string label = DescribeMethod(method);
      if (matches.Count == 0) {
        throw new InvalidOperationException(
          "The MCP resource '" + registration.Name + "' selects '" + label + "', but no operation included into the MCP facade " +
          "(IncludeOperation / IncludeOperationsFromApiGroup) executes this method. Include the operation (e.g. the API group of its UJMW controller)."
        );
      }
      if (matches.Count > 1) {
        List<string> routes = new List<string>();
        foreach (ApiDescription match in matches) {
          routes.Add(match.HttpMethod + " /" + McpToolCatalog.NormalizeRelativePath(match.RelativePath));
        }
        throw new InvalidOperationException(
          "The MCP resource '" + registration.Name + "' selects '" + label + "', which is executed by more than one included operation (" +
          string.Join(", ", routes.ToArray()) + "). Include only one of them into the MCP facade."
        );
      }

      isUjmw = matchIsUjmw[0];
      return matches[0];
    }

    /// <summary>
    /// True if the action is the UJMW action of the contract method. UJMW names actions by the (DisplayName-)
    /// name of the contract method, so the name must be unique within the contract (overloads are ambiguous).
    /// </summary>
    private bool IsUjmwActionFor(ControllerActionDescriptor action, ApiDescription candidate, Type contractType, MethodInfo method) {

      if (!method.DeclaringType.IsAssignableFrom(contractType)) {
        return false;
      }
      if (!string.Equals(candidate.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)) {
        return false;
      }

      string actionName = GetUjmwActionName(method);
      if (!string.Equals(action.MethodInfo.Name, actionName, StringComparison.Ordinal)) {
        return false;
      }

      List<MethodInfo> sameNamed = new List<MethodInfo>();
      foreach (MethodInfo contractMethod in CollectContractMethods(contractType)) {
        if (!contractMethod.IsSpecialName && string.Equals(GetUjmwActionName(contractMethod), actionName, StringComparison.Ordinal)) {
          if (!ContainsMethod(sameNamed, contractMethod)) {
            sameNamed.Add(contractMethod);
          }
        }
      }
      if (sameNamed.Count > 1) {
        throw new InvalidOperationException(
          "The method '" + DescribeMethod(method) + "' cannot be exposed as MCP resource, because the UJMW contract '" + contractType.Name +
          "' has more than one method with the action name '" + actionName + "' (overloads are ambiguous for UJMW)."
        );
      }

      return true;
    }

    /// <summary>
    /// True if the action method of a hand-written controller implements the contract method (interface map).
    /// </summary>
    private static bool IsImplementingAction(ControllerActionDescriptor action, Type controllerType, MethodInfo method) {

      Type interfaceType = method.DeclaringType;
      if (interfaceType == null || !interfaceType.IsInterface || !interfaceType.IsAssignableFrom(controllerType) || controllerType.IsInterface) {
        return false;
      }

      InterfaceMapping map = controllerType.GetInterfaceMap(interfaceType);
      for (int i = 0; i < map.InterfaceMethods.Length; i++) {
        if (IsSameMethod(map.InterfaceMethods[i], method)) {
          return IsSameMethod(map.TargetMethods[i], action.MethodInfo);
        }
      }

      return false;
    }

    /// <summary>
    /// Creates the resolved resource (URI, description, invocation target, argument mapping).
    /// </summary>
    private McpResourceDefinition CreateDefinition(McpResourceRegistration registration, ApiDescription target, bool isUjmw) {

      ControllerActionDescriptor action = (ControllerActionDescriptor)target.ActionDescriptor;
      string label = DescribeMethod(registration.ContractMethod);

      if (string.IsNullOrWhiteSpace(target.HttpMethod)) {
        throw new InvalidOperationException("The operation executing '" + label + "' (MCP resource '" + registration.Name + "') has no HTTP method constraint.");
      }

      ApiParameterDescription flattenedBodyParameter = null;
      bool supportsRequestSideChannel = false;
      string[] argumentKeys;

      if (isUjmw) {

        if (typeof(Stream).IsAssignableFrom(registration.ResultType)) {
          throw new InvalidOperationException("The MCP resource '" + registration.Name + "' cannot be exposed: UJMW cannot transport the Stream result of '" + label + "'.");
        }

        flattenedBodyParameter = GetSingleBodyParameter(target, registration.Name, label);
        supportsRequestSideChannel = (flattenedBodyParameter.Type != null && flattenedBodyParameter.Type.GetProperty(McpResourceExpressionAnalyzer.SideChannelParameterName) != null);

        ParameterInfo[] contractParameters = registration.ContractMethod.GetParameters();
        argumentKeys = new string[contractParameters.Length];
        for (int i = 0; i < contractParameters.Length; i++) {
          argumentKeys[i] = contractParameters[i].Name;
        }
      }
      else {
        argumentKeys = GetActionArgumentKeys(action, target, registration.Name, label);
      }

      string relativePath = McpToolCatalog.NormalizeRelativePath(target.RelativePath);
      string uriBase = McpResourceUriCodec.BuildUriBase(GetRouteNamespace(relativePath, action), registration.Name);
      string uriTemplate = McpResourceUriCodec.BuildUriTemplate(uriBase, registration.ExternalParameters);
      string description = this.CreateDescription(registration, action, supportsRequestSideChannel);
      string mimeType = InferMimeType(registration.ResultType);

      McpOperationRegistration targetRegistration = new McpOperationRegistration(registration.Name, target.HttpMethod, relativePath, description);
      McpToolDefinition invocationTarget = new McpToolDefinition(registration.Name, description, null, target, targetRegistration, flattenedBodyParameter);

      return new McpResourceDefinition(
        registration, uriBase, uriTemplate, description, mimeType, invocationTarget, isUjmw, supportsRequestSideChannel, argumentKeys
      );
    }

    /// <summary>
    /// Returns the single JSON body parameter (the UJMW request envelope).
    /// </summary>
    private static ApiParameterDescription GetSingleBodyParameter(ApiDescription target, string resourceName, string label) {

      ApiParameterDescription bodyParameter = null;
      foreach (ApiParameterDescription parameter in target.ParameterDescriptions) {
        if (parameter.Source == null || !parameter.Source.CanAcceptDataFrom(BindingSource.Body)) {
          continue;
        }
        if (bodyParameter != null) {
          bodyParameter = null;
          break;
        }
        bodyParameter = parameter;
      }

      if (bodyParameter == null) {
        throw new InvalidOperationException("The UJMW operation executing '" + label + "' (MCP resource '" + resourceName + "') has no single JSON request envelope.");
      }
      return bodyParameter;
    }

    /// <summary>
    /// Maps each action parameter (by position = contract parameter position) to the name of its API parameter.
    /// </summary>
    private static string[] GetActionArgumentKeys(ControllerActionDescriptor action, ApiDescription target, string resourceName, string label) {

      ParameterInfo[] actionParameters = action.MethodInfo.GetParameters();
      string[] argumentKeys = new string[actionParameters.Length];

      for (int i = 0; i < actionParameters.Length; i++) {

        List<ApiParameterDescription> descriptions = new List<ApiParameterDescription>();
        foreach (ApiParameterDescription parameter in target.ParameterDescriptions) {
          if (parameter.ParameterDescriptor != null && string.Equals(parameter.ParameterDescriptor.Name, actionParameters[i].Name, StringComparison.Ordinal)) {
            descriptions.Add(parameter);
          }
        }

        if (descriptions.Count != 1) {
          throw new InvalidOperationException(
            "The parameter '" + actionParameters[i].Name + "' of the operation executing '" + label + "' (MCP resource '" + resourceName +
            "') cannot be mapped to a single route, query or body value (expanded query models and injected parameters are not supported for resources)."
          );
        }
        argumentKeys[i] = descriptions[0].Name;
      }

      return argumentKeys;
    }

    /// <summary>
    /// Builds the resource description: XML summary of the operation plus concise URI parameter hints.
    /// </summary>
    private string CreateDescription(McpResourceRegistration registration, ControllerActionDescriptor action, bool supportsRequestSideChannel) {

      McpOperationDocumentation documentation = _DocumentationProvider.GetDocumentation(action);
      StringBuilder description = new StringBuilder();
      if (documentation != null && !string.IsNullOrWhiteSpace(documentation.Summary)) {
        description.Append(documentation.Summary.Trim());
      }
      else {
        description.Append("Result of '").Append(DescribeMethod(registration.ContractMethod)).Append("'.");
      }

      if (registration.ExternalParameters.Length > 0) {

        description.Append("\nURI parameters (all required): ");
        List<string> hints = new List<string>();
        foreach (ParameterExpression parameter in registration.ExternalParameters) {
          hints.Add(parameter.Name + " (" + McpResourceUriCodec.DescribeType(parameter.Type) + ")");
        }
        description.Append(string.Join(", ", hints.ToArray())).Append('.');
        description.Append("\nValues are percent-encoded (UTF-8); complex values as compact JSON; null as 'null' ('~null' for strings, a leading '~' is written as '~~').");
      }

      if (supportsRequestSideChannel) {
        description.Append("\nOptional URI parameter '_': UJMW side channel as JSON object with string values.");
      }

      return description.ToString();
    }

    /// <summary>
    /// Returns the route namespace (the relative path without the action segment and without route parameters),
    /// e.g. 'calendar/GetEvents' -&gt; 'calendar'. Falls back to the controller name.
    /// </summary>
    private static string GetRouteNamespace(string relativePath, ControllerActionDescriptor action) {

      List<string> segments = new List<string>();
      string[] parts = relativePath.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      for (int i = 0; i < parts.Length - 1; i++) {
        if (parts[i].IndexOf('{') < 0) {
          segments.Add(parts[i]);
        }
      }

      if (segments.Count == 0) {
        return action.ControllerName;
      }
      return string.Join("/", segments.ToArray());
    }

    private static string InferMimeType(Type resultType) {
      if (resultType == typeof(string)) {
        return "text/plain";
      }
      if (resultType == typeof(byte[]) || typeof(Stream).IsAssignableFrom(resultType)) {
        return "application/octet-stream";
      }
      return "application/json";
    }

    /// <summary>
    /// Returns the contract type of a UJMW dynamic controller (generic argument of 'DynamicControllerBase&lt;T&gt;') or null.
    /// </summary>
    internal static Type GetUjmwContractType(Type controllerType) {
      Type current = controllerType;
      while (current != null) {
        if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(DynamicUjmwControllerFactory.DynamicControllerBase<>)) {
          return current.GetGenericArguments()[0];
        }
        current = current.BaseType;
      }
      return null;
    }

    /// <summary>
    /// Returns the action name UJMW uses for a contract method (DisplayName override or method name, first character
    /// upper case, '-' starts a new upper case word) - same rule as the UJMW controller factory.
    /// </summary>
    internal static string GetUjmwActionName(MethodInfo method) {

      string name = method.Name;
      System.ComponentModel.DisplayNameAttribute displayName = method.GetCustomAttribute<System.ComponentModel.DisplayNameAttribute>();
      if (displayName != null && !string.IsNullOrEmpty(displayName.DisplayName)) {
        name = displayName.DisplayName;
      }

      StringBuilder result = new StringBuilder();
      for (int i = 0; i < name.Length; i++) {
        if (i == 0) {
          result.Append(char.ToUpper(name[i]));
        }
        else if (name[i] == '-') {
          if (i + 1 < name.Length) {
            result.Append(char.ToUpper(name[i + 1]));
            i++;
          }
        }
        else {
          result.Append(name[i]);
        }
      }

      return result.ToString();
    }

    private static List<MethodInfo> CollectContractMethods(Type contractType) {
      List<MethodInfo> methods = new List<MethodInfo>();
      methods.AddRange(contractType.GetMethods());
      foreach (Type inheritedInterface in contractType.GetInterfaces()) {
        methods.AddRange(inheritedInterface.GetMethods());
      }
      return methods;
    }

    private static bool ContainsMethod(List<MethodInfo> methods, MethodInfo method) {
      foreach (MethodInfo existing in methods) {
        if (IsSameMethod(existing, method)) {
          return true;
        }
      }
      return false;
    }

    private static bool IsSameMethod(MethodInfo first, MethodInfo second) {
      return first.MetadataToken == second.MetadataToken && first.Module == second.Module && first.DeclaringType == second.DeclaringType;
    }

    private static string DescribeMethod(MethodInfo method) {
      List<string> parameterTypes = new List<string>();
      foreach (ParameterInfo parameter in method.GetParameters()) {
        parameterTypes.Add(parameter.ParameterType.Name);
      }
      return method.DeclaringType.Name + "." + method.Name + "(" + string.Join(", ", parameterTypes.ToArray()) + ")";
    }

  }

}
