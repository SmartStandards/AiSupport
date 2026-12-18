namespace AI.SmartStandards {

  /// <summary>
  /// Implementation of the side channel test contract.
  /// </summary>
  public class McpResourceSideChannelTestService : IMcpResourceSideChannelTestService {

    public byte[] GetBytes(int size) {
      byte[] result = new byte[size];
      for (int i = 0; i < size; i++) {
        result[i] = (byte)(i + 1);
      }
      return result;
    }

  }

}
