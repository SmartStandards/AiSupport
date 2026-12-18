using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace AI.SmartStandards {

  /// <summary>
  /// Binds the query of a requested resource URI to the external lambda parameters, evaluates the argument adapter
  /// (never the service itself) and creates the argument object for the target invocation.
  /// </summary>
  internal static class McpResourceArgumentBinder {

    /// <summary>
    /// Creates the target arguments (keyed by envelope property or action parameter name) for a resource read.
    /// Every external parameter is required; unknown parameters are rejected; the reserved parameter '_' is only
    /// accepted if the target supports the UJMW request side channel.
    /// </summary>
    /// <param name="resource">The resolved resource.</param>
    /// <param name="query">The raw (still percent-encoded) query of the requested URI (may be null).</param>
    /// <exception cref="McpResourceParameterException">The query does not match the resource parameters.</exception>
    public static JObject Bind(McpResourceDefinition resource, string query) {

      Dictionary<string, string> pairs = McpResourceUriCodec.ParseQuery(query);
      ParameterExpression[] externalParameters = resource.Registration.ExternalParameters;

      string sideChannelText = null;
      foreach (KeyValuePair<string, string> pair in pairs) {

        if (string.Equals(pair.Key, McpResourceExpressionAnalyzer.SideChannelParameterName, StringComparison.Ordinal)) {
          if (!resource.SupportsRequestSideChannel) {
            throw new McpResourceParameterException("The resource does not support the side channel parameter '_'.");
          }
          sideChannelText = pair.Value;
          continue;
        }

        if (IndexOf(externalParameters, pair.Key) < 0) {
          throw new McpResourceParameterException("The resource URI contains the unknown parameter '" + Truncate(pair.Key) + "'.");
        }

      }

      object[] values = new object[externalParameters.Length];
      for (int i = 0; i < externalParameters.Length; i++) {

        string text;
        if (!pairs.TryGetValue(externalParameters[i].Name, out text)) {
          throw new McpResourceParameterException("The resource URI parameter '" + externalParameters[i].Name + "' is missing.");
        }

        values[i] = McpResourceUriCodec.DecodeValue(text, externalParameters[i].Type, externalParameters[i].Name);
      }

      object[] contractArguments = resource.Registration.Adapter.Invoke(values);

      JsonSerializer serializer = JsonSerializer.Create(McpResourceUriCodec.CreateSerializerSettings());
      JObject arguments = new JObject();
      for (int i = 0; i < contractArguments.Length; i++) {
        if (contractArguments[i] == null) {
          arguments[resource.ArgumentKeys[i]] = JValue.CreateNull();
        }
        else {
          arguments[resource.ArgumentKeys[i]] = JToken.FromObject(contractArguments[i], serializer);
        }
      }

      if (sideChannelText != null) {
        Dictionary<string, string> sideChannel = McpResourceUriCodec.DecodeSideChannel(sideChannelText);
        JObject sideChannelObject = new JObject();
        foreach (KeyValuePair<string, string> entry in sideChannel) {
          sideChannelObject[entry.Key] = entry.Value;
        }
        arguments[McpResourceExpressionAnalyzer.SideChannelParameterName] = sideChannelObject;
      }

      return arguments;
    }

    private static int IndexOf(ParameterExpression[] parameters, string name) {
      for (int i = 0; i < parameters.Length; i++) {
        if (string.Equals(parameters[i].Name, name, StringComparison.Ordinal)) {
          return i;
        }
      }
      return -1;
    }

    /// <summary>
    /// Limits client-provided parameter names within error messages.
    /// </summary>
    private static string Truncate(string text) {
      if (text.Length > 64) {
        return text.Substring(0, 64) + "...";
      }
      return text;
    }

  }

}
