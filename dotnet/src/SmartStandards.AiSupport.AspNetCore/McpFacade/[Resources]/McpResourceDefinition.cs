namespace AI.SmartStandards {

  /// <summary>
  /// Immutable, resolved MCP resource: registration + URI identity + the target API action (as invocation target,
  /// executed through the same MVC/UJMW pipeline as tools).
  /// </summary>
  internal sealed class McpResourceDefinition {

    private readonly McpResourceRegistration _Registration;
    private readonly string _UriBase;
    private readonly string _UriTemplate;
    private readonly string _Description;
    private readonly string _MimeType;
    private readonly McpToolDefinition _Target;
    private readonly bool _IsUjmwEnvelope;
    private readonly bool _SupportsRequestSideChannel;
    private readonly string[] _ArgumentKeys;

    public McpResourceDefinition(
      McpResourceRegistration registration,
      string uriBase,
      string uriTemplate,
      string description,
      string mimeType,
      McpToolDefinition target,
      bool isUjmwEnvelope,
      bool supportsRequestSideChannel,
      string[] argumentKeys
    ) {
      _Registration = registration;
      _UriBase = uriBase;
      _UriTemplate = uriTemplate;
      _Description = description;
      _MimeType = mimeType;
      _Target = target;
      _IsUjmwEnvelope = isUjmwEnvelope;
      _SupportsRequestSideChannel = supportsRequestSideChannel;
      _ArgumentKeys = argumentKeys;
    }

    public McpResourceRegistration Registration {
      get {
        return _Registration;
      }
    }

    public string Name {
      get {
        return _Registration.Name;
      }
    }

    /// <summary>
    /// True if the resource has external parameters (published via 'resources/templates/list').
    /// </summary>
    public bool IsTemplate {
      get {
        return _Registration.ExternalParameters.Length > 0;
      }
    }

    /// <summary>
    /// The canonical URI without query (= the complete URI of fixed resources).
    /// </summary>
    public string UriBase {
      get {
        return _UriBase;
      }
    }

    /// <summary>
    /// The RFC 6570 URI template (equals UriBase for fixed resources).
    /// </summary>
    public string UriTemplate {
      get {
        return _UriTemplate;
      }
    }

    public string Description {
      get {
        return _Description;
      }
    }

    /// <summary>
    /// The MIME type inferred from the result type (the effective type of a read may differ for non-JSON targets).
    /// </summary>
    public string MimeType {
      get {
        return _MimeType;
      }
    }

    /// <summary>
    /// The invocation target (API action, HTTP method, relative path, flattened body parameter); has no input schema.
    /// </summary>
    public McpToolDefinition Target {
      get {
        return _Target;
      }
    }

    /// <summary>
    /// True if the target is a UJMW dynamic controller action (request/response envelope).
    /// </summary>
    public bool IsUjmwEnvelope {
      get {
        return _IsUjmwEnvelope;
      }
    }

    /// <summary>
    /// True if the target request envelope has the UJMW side channel property '_' (enables the URI parameter '_').
    /// </summary>
    public bool SupportsRequestSideChannel {
      get {
        return _SupportsRequestSideChannel;
      }
    }

    /// <summary>
    /// The argument names (envelope property or action parameter) for each contract method parameter (by position).
    /// </summary>
    public string[] ArgumentKeys {
      get {
        return _ArgumentKeys;
      }
    }

  }

}
