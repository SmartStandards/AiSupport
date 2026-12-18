using System;

namespace AI.SmartStandards {

  /// <summary>
  /// Thrown if the parameters of a resource URI are invalid (answered with JSON-RPC error -32602).
  /// The message must never contain client supplied values.
  /// </summary>
  internal sealed class McpResourceParameterException : Exception {

    public McpResourceParameterException(string message) : base(message) {
    }

  }

}
