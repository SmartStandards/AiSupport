using System;

namespace AI.SmartStandards {

  /// <summary>
  /// Thrown if a resource could not be read; carries the JSON-RPC error code (-32002 not found, -32602 invalid params,
  /// -32603 internal error) and an already sanitized message for the client.
  /// </summary>
  internal sealed class McpResourceReadException : Exception {

    /// <summary>
    /// JSON-RPC error code for 'Resource not found' (MCP specification).
    /// </summary>
    internal const int ResourceNotFound = -32002;

    /// <summary>
    /// JSON-RPC error code for invalid parameters.
    /// </summary>
    internal const int InvalidParams = -32602;

    /// <summary>
    /// JSON-RPC error code for internal errors.
    /// </summary>
    internal const int InternalError = -32603;

    private readonly int _Code;

    public McpResourceReadException(int code, string message) : base(message) {
      _Code = code;
    }

    /// <summary>
    /// The JSON-RPC error code.
    /// </summary>
    public int Code {
      get {
        return _Code;
      }
    }

  }

}
