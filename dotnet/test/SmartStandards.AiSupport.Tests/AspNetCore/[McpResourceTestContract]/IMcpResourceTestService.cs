using System;
using System.Collections.Generic;

namespace AI.SmartStandards {

  /// <summary>
  /// MCP-independent test contract which is exposed via a UJMW dynamic controller and partially declared as MCP resources.
  /// </summary>
  public interface IMcpResourceTestService {

    /// <summary>
    /// Returns all categories (fixed resource without external parameters).
    /// </summary>
    string[] GetCategories();

    /// <summary>
    /// Records all received values and returns the received text (templated resource with many plain and JSON codecs).
    /// </summary>
    string DescribeValues(
      string text, string optionalText, int number, double ratio, DateTime moment, Guid id,
      McpResourceTestKind kind, McpResourceTestFilter filter, int[] numbers, Dictionary<string, string> tags, int? missing
    );

    /// <summary>
    /// Returns the filter combined with paging information (target of an argument adapter with hidden constants).
    /// </summary>
    McpResourceTestFilter[] FindFilters(McpResourceTestFilter filter, int pageIndex, int pageSize);

    /// <summary>
    /// Returns 'size' bytes (1, 2, 3, ...).
    /// </summary>
    byte[] GetBlob(int size);

    /// <summary>
    /// Returns null.
    /// </summary>
    string GetNothing();

    /// <summary>
    /// Always throws (backend failure).
    /// </summary>
    string Fail();

    /// <summary>
    /// Not declared as resource (remains a regular tool).
    /// </summary>
    int CountCalls();

  }

}
