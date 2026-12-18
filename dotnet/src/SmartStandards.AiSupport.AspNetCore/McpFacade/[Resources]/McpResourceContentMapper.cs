using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;

namespace AI.SmartStandards {

  /// <summary>
  /// Maps the raw target response of a resource read to an MCP ResourceContents item (text or blob).
  /// </summary>
  internal static class McpResourceContentMapper {

    /// <summary>
    /// The '_meta' key carrying a non-empty UJMW response side channel.
    /// </summary>
    public const string SideChannelMetaKey = "ujmw/sideChannel";

    /// <summary>
    /// Creates the content item or throws McpResourceReadException / McpAuthenticationRequiredException.
    /// </summary>
    /// <param name="resource">The resolved resource.</param>
    /// <param name="response">The raw target response.</param>
    /// <param name="requestedUri">The URI requested by the client (returned unchanged).</param>
    public static JObject CreateContent(McpResourceDefinition resource, McpTargetResponse response, string requestedUri) {

      if (!response.IsAuthorized) {
        throw new McpResourceReadException(McpResourceReadException.InternalError, "Access to the resource was denied.");
      }
      if (response.StatusCode == StatusCodes.Status401Unauthorized) {
        throw new McpAuthenticationRequiredException(response.ChallengeHeaders);
      }
      if (response.StatusCode == StatusCodes.Status404NotFound) {
        throw new McpResourceReadException(McpResourceReadException.ResourceNotFound, "The resource was not found.");
      }

      string mediaType = GetMediaType(response.ContentType);

      if (response.StatusCode >= 400) {
        string errorBody = McpToolInvoker.DecodeText(response.Body);
        JToken errorToken = TryParseJson(errorBody);
        string message = McpToolInvoker.ExtractErrorMessage(errorToken, errorBody, response.StatusCode);
        throw new McpResourceReadException(McpResourceReadException.InternalError, message);
      }

      JToken value;
      JObject sideChannel = null;

      if (resource.IsUjmwEnvelope) {

        JObject envelope = TryParseJson(McpToolInvoker.DecodeText(response.Body)) as JObject;
        if (envelope == null) {
          throw new McpResourceReadException(McpResourceReadException.InternalError, "The target returned an invalid UJMW response.");
        }

        JToken fault = envelope.GetValue("fault", StringComparison.OrdinalIgnoreCase);
        if (IsFault(fault)) {
          string faultMessage;
          if (fault.Type == JTokenType.String) {
            faultMessage = fault.Value<string>();
          }
          else {
            faultMessage = fault.ToString(Formatting.None);
          }
          throw new McpResourceReadException(McpResourceReadException.InternalError, faultMessage);
        }

        value = envelope.GetValue("return", StringComparison.OrdinalIgnoreCase);
        sideChannel = envelope.GetValue("_", StringComparison.OrdinalIgnoreCase) as JObject;

      }
      else if (IsJsonMediaType(mediaType)) {
        value = TryParseJson(McpToolInvoker.DecodeText(response.Body));
      }
      else if (mediaType != null && mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)) {
        return CreateTextContent(requestedUri, mediaType, McpToolInvoker.DecodeText(response.Body), null);
      }
      else {
        string blobMediaType = mediaType;
        if (string.IsNullOrEmpty(blobMediaType)) {
          blobMediaType = "application/octet-stream";
        }
        return CreateBlobContent(requestedUri, blobMediaType, Convert.ToBase64String(response.Body), null);
      }

      return CreateTypedContent(resource.Registration.ResultType, value, requestedUri, sideChannel);
    }

    /// <summary>
    /// Maps the (unwrapped) result value according to the declared result type of the contract method.
    /// </summary>
    private static JObject CreateTypedContent(Type resultType, JToken value, string requestedUri, JObject sideChannel) {

      if (value == null || value.Type == JTokenType.Null || value.Type == JTokenType.Undefined) {
        return CreateTextContent(requestedUri, "application/json", "null", sideChannel);
      }

      if (resultType == typeof(string) && value.Type == JTokenType.String) {
        return CreateTextContent(requestedUri, "text/plain", value.Value<string>(), sideChannel);
      }

      if (resultType == typeof(byte[]) && value.Type == JTokenType.String) {
        //Newtonsoft serializes byte arrays as base64 strings already
        return CreateBlobContent(requestedUri, "application/octet-stream", value.Value<string>(), sideChannel);
      }

      return CreateTextContent(requestedUri, "application/json", value.ToString(Formatting.None), sideChannel);
    }

    private static JObject CreateTextContent(string uri, string mimeType, string text, JObject sideChannel) {
      JObject content = new JObject();
      content["uri"] = uri;
      content["mimeType"] = mimeType;
      content["text"] = text;
      AddSideChannel(content, sideChannel);
      return content;
    }

    private static JObject CreateBlobContent(string uri, string mimeType, string base64, JObject sideChannel) {
      JObject content = new JObject();
      content["uri"] = uri;
      content["mimeType"] = mimeType;
      content["blob"] = base64;
      AddSideChannel(content, sideChannel);
      return content;
    }

    private static void AddSideChannel(JObject content, JObject sideChannel) {
      if (sideChannel == null || !sideChannel.HasValues) {
        return;
      }
      JObject meta = new JObject();
      meta[SideChannelMetaKey] = sideChannel;
      content["_meta"] = meta;
    }

    private static bool IsFault(JToken fault) {
      if (fault == null || fault.Type == JTokenType.Null || fault.Type == JTokenType.Undefined) {
        return false;
      }
      if (fault.Type == JTokenType.String && string.IsNullOrEmpty(fault.Value<string>())) {
        return false;
      }
      return true;
    }

    /// <summary>
    /// Returns the media type without parameters (e.g. 'text/plain' for 'text/plain; charset=utf-8') or null.
    /// </summary>
    private static string GetMediaType(string contentType) {
      if (string.IsNullOrWhiteSpace(contentType)) {
        return null;
      }
      int separatorIndex = contentType.IndexOf(';');
      if (separatorIndex >= 0) {
        return contentType.Substring(0, separatorIndex).Trim();
      }
      return contentType.Trim();
    }

    private static bool IsJsonMediaType(string mediaType) {
      if (mediaType == null) {
        return false;
      }
      if (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase)) {
        return true;
      }
      return mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Parses JSON without date conversion (values are returned exactly as serialized by the target); returns null
    /// for empty or invalid content.
    /// </summary>
    private static JToken TryParseJson(string text) {

      if (string.IsNullOrWhiteSpace(text)) {
        return null;
      }

      try {
        using (StringReader stringReader = new StringReader(text)) {
          using (JsonTextReader reader = new JsonTextReader(stringReader)) {
            reader.DateParseHandling = DateParseHandling.None;
            return JToken.ReadFrom(reader);
          }
        }
      }
      catch (JsonException) {
        return null;
      }
    }

  }

}
