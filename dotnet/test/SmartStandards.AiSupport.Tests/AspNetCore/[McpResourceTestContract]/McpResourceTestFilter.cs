namespace AI.SmartStandards {

  /// <summary>
  /// DTO used to verify JSON-encoded URI parameters and DTO construction within argument adapters.
  /// </summary>
  public class McpResourceTestFilter {

    private string _Category;
    private bool _Active;
    private int _PageIndex;
    private int _PageSize;
    private McpResourceTestFilter _Child;

    public string Category {
      get {
        return _Category;
      }
      set {
        _Category = value;
      }
    }

    public bool Active {
      get {
        return _Active;
      }
      set {
        _Active = value;
      }
    }

    public int PageIndex {
      get {
        return _PageIndex;
      }
      set {
        _PageIndex = value;
      }
    }

    public int PageSize {
      get {
        return _PageSize;
      }
      set {
        _PageSize = value;
      }
    }

    public McpResourceTestFilter Child {
      get {
        return _Child;
      }
      set {
        _Child = value;
      }
    }

  }

}
