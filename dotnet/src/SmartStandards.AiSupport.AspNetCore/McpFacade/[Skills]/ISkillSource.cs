namespace AI.SmartStandards {

  /// <summary>
  /// Supplies skills (Agent Skills format: 'SKILL.md' with an optional YAML front matter containing 'name' and
  /// 'description') which are exposed by the MCP facade itself (see 'McpFacadeOptions.ExposeSkills').
  /// Skills are NOT routed through UJMW contracts - the facade is their publisher, not a proxy.
  /// Out-of-the-box implementations: 'AgentSkillsDirectorySource', 'EmbeddedSkillFileSource' and
  /// 'DelegateBasedSkillSource' (incl. an overload which is signature-compatible with 'IAfsRepository').
  /// </summary>
  public interface ISkillSource {

    /// <summary>
    /// Returns the names of all skills provided by this source.
    /// </summary>
    string[] GetSkillNames();

    /// <summary>
    /// Returns the description of the given skill (taken from the front matter header),
    /// an empty string if the skill has no description, or null if the skill is unknown.
    /// </summary>
    string GetSkillDescription(string skillName);

    /// <summary>
    /// Returns the complete content of the given skill (including its front matter header),
    /// or null if the skill is unknown.
    /// </summary>
    string GetSkillContent(string skillName);

  }

}
