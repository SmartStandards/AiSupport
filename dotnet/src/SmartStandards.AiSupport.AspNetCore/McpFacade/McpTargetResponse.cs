using System.Collections.Generic;

namespace AI.SmartStandards {

  /// <summary>
  /// Raw outcome of an in-process target action invocation (shared by tools and resources).
  /// </summary>
  internal sealed class McpTargetResponse {

    private readonly bool _IsAuthorized;
    private readonly int _StatusCode;
    private readonly string _ContentType;
    private readonly byte[] _Body;
    private readonly KeyValuePair<string, string>[] _ChallengeHeaders;

    public McpTargetResponse(bool isAuthorized, int statusCode, string contentType, byte[] body, KeyValuePair<string, string>[] challengeHeaders) {
      _IsAuthorized = isAuthorized;
      _StatusCode = statusCode;
      _ContentType = contentType;
      _Body = body;
      _ChallengeHeaders = challengeHeaders;
    }

    /// <summary>
    /// False if the target action authorization (policy of the endpoint metadata) failed; the action was not invoked.
    /// </summary>
    public bool IsAuthorized {
      get {
        return _IsAuthorized;
      }
    }

    public int StatusCode {
      get {
        return _StatusCode;
      }
    }

    /// <summary>
    /// The response content type of the target (may be null).
    /// </summary>
    public string ContentType {
      get {
        return _ContentType;
      }
    }

    public byte[] Body {
      get {
        return _Body;
      }
    }

    /// <summary>
    /// The 'WWW-Authenticate' headers of the target response (relevant for HTTP 401).
    /// </summary>
    public KeyValuePair<string, string>[] ChallengeHeaders {
      get {
        return _ChallengeHeaders;
      }
    }

  }

}
