namespace AI.SmartStandards {

  /// <summary>
  /// Separate test contract for a UJMW controller with request side channel (UJMW caches the generated controller type
  /// per contract interface, so the side channel configuration requires an own interface).
  /// </summary>
  public interface IMcpResourceSideChannelTestService {

    /// <summary>
    /// Returns 'size' bytes (1, 2, 3, ...).
    /// </summary>
    byte[] GetBytes(int size);

  }

}
