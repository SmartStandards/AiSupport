namespace AI.SmartStandards {

  /// <summary>
  /// A skill which is exposed by the MCP facade, together with the source providing it.
  /// </summary>
  internal sealed class McpSkillDescriptor {

    private readonly string _Name;
    private readonly string _Description;
    private readonly ISkillSource _Source;

    public McpSkillDescriptor(string name, string description, ISkillSource source) {
      _Name = name;
      _Description = description;
      _Source = source;
    }

    public string Name {
      get {
        return _Name;
      }
    }

    public string Description {
      get {
        return _Description;
      }
    }

    public ISkillSource Source {
      get {
        return _Source;
      }
    }

    /// <summary>
    /// The MCP resource URI of the skill ('skill://&lt;name&gt;/SKILL.md').
    /// </summary>
    public string ResourceUri {
      get {
        return McpSkillCatalog.BuildResourceUri(_Name);
      }
    }

  }

}
