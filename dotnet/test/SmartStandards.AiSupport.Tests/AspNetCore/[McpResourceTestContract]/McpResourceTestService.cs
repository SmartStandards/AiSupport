using System;
using System.Collections.Generic;
using System.Threading;

namespace AI.SmartStandards {

  /// <summary>
  /// Recording implementation of the MCP resource test contract.
  /// </summary>
  public class McpResourceTestService : IMcpResourceTestService {

    private int _CallCount;
    private object[] _LastValues;
    private object[] _LastFindArguments;

    /// <summary>
    /// The values received by the last 'DescribeValues' call.
    /// </summary>
    public object[] LastValues {
      get {
        return _LastValues;
      }
      private set {
        _LastValues = value;
      }
    }

    /// <summary>
    /// The arguments received by the last 'FindFilters' call.
    /// </summary>
    public object[] LastFindArguments {
      get {
        return _LastFindArguments;
      }
      private set {
        _LastFindArguments = value;
      }
    }

    /// <summary>
    /// Number of service calls (all methods).
    /// </summary>
    public int CallCount {
      get {
        return _CallCount;
      }
    }

    public string[] GetCategories() {
      Interlocked.Increment(ref _CallCount);
      return new string[] { "alpha", "beta" };
    }

    public string DescribeValues(
      string text, string optionalText, int number, double ratio, DateTime moment, Guid id,
      McpResourceTestKind kind, McpResourceTestFilter filter, int[] numbers, Dictionary<string, string> tags, int? missing
    ) {
      Interlocked.Increment(ref _CallCount);
      this.LastValues = new object[] { text, optionalText, number, ratio, moment, id, kind, filter, numbers, tags, missing };
      return text;
    }

    public McpResourceTestFilter[] FindFilters(McpResourceTestFilter filter, int pageIndex, int pageSize) {
      Interlocked.Increment(ref _CallCount);
      this.LastFindArguments = new object[] { filter, pageIndex, pageSize };
      filter.PageIndex = pageIndex;
      filter.PageSize = pageSize;
      return new McpResourceTestFilter[] { filter };
    }

    public byte[] GetBlob(int size) {
      Interlocked.Increment(ref _CallCount);
      byte[] result = new byte[size];
      for (int i = 0; i < size; i++) {
        result[i] = (byte)(i + 1);
      }
      return result;
    }

    public string GetNothing() {
      Interlocked.Increment(ref _CallCount);
      return null;
    }

    public string Fail() {
      Interlocked.Increment(ref _CallCount);
      throw new InvalidOperationException("Backend failure (secret detail).");
    }

    public int CountCalls() {
      return _CallCount;
    }

  }

}
