using Logging.SmartStandards.CopyForAI.SmartStandards;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;

namespace AI.SmartStandards {

  /// <summary>
  /// Aggregates the skill sources registered via 'McpFacadeOptions.ExposeSkills'. The facade itself is the
  /// publisher of these skills (no UJMW routing, no proxy). Skills are offered as MCP resources
  /// ('skill://&lt;name&gt;/SKILL.md') and as MCP prompts. If several sources provide the same skill name,
  /// the source registered first wins. A failing source is logged and skipped, so that it cannot break the facade.
  /// </summary>
  internal sealed class McpSkillCatalog {

    internal const string ResourceUriScheme = "skill://";
    internal const string ResourceUriSuffix = "/" + SkillFrontMatter.SkillFileName;
    internal const string SkillMimeType = "text/markdown";

    private readonly IOptions<McpFacadeOptions> _Options;

    public McpSkillCatalog(IOptions<McpFacadeOptions> options) {
      _Options = options;
    }

    /// <summary>
    /// True, if at least one skill source has been registered.
    /// </summary>
    public bool HasSkillSources {
      get {
        return (_Options.Value.GetExposedSkillSources().Length > 0);
      }
    }

    /// <summary>
    /// Returns all exposed skills (first registered source wins on name collisions).
    /// </summary>
    public McpSkillDescriptor[] GetSkills() {

      List<McpSkillDescriptor> skills = new List<McpSkillDescriptor>();
      HashSet<string> knownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      foreach (ISkillSource source in _Options.Value.GetExposedSkillSources()) {

        string[] skillNames;

        try {
          skillNames = source.GetSkillNames();
        } catch (Exception ex) {
          DevLogger.LogError(ex);
          continue;
        }

        if (skillNames == null) {
          continue;
        }

        foreach (string skillName in skillNames) {

          if (string.IsNullOrWhiteSpace(skillName) || knownNames.Contains(skillName)) {
            continue;
          }

          string description;

          try {
            description = source.GetSkillDescription(skillName);
          } catch (Exception ex) {
            DevLogger.LogError(ex);
            continue;
          }

          if (description == null) {
            description = string.Empty;
          }

          knownNames.Add(skillName);
          skills.Add(new McpSkillDescriptor(skillName, description, source));
        }

      }

      return skills.ToArray();
    }

    /// <summary>
    /// Returns the exposed skill with the given name or null. Only listed skills are resolved, so that
    /// arbitrary names are never passed to the content delegates of a source.
    /// </summary>
    public McpSkillDescriptor GetSkill(string skillName) {

      if (string.IsNullOrWhiteSpace(skillName)) {
        return null;
      }

      foreach (McpSkillDescriptor skill in this.GetSkills()) {

        if (string.Equals(skill.Name, skillName, StringComparison.OrdinalIgnoreCase)) {
          return skill;
        }

      }

      return null;
    }

    /// <summary>
    /// Loads the complete content of the given skill (null if the skill is unknown or its source failed).
    /// </summary>
    public string GetSkillContent(McpSkillDescriptor skill) {

      if (skill == null) {
        return null;
      }

      try {
        return skill.Source.GetSkillContent(skill.Name);
      } catch (Exception ex) {
        DevLogger.LogError(ex);
        return null;
      }

    }

    /// <summary>
    /// Builds the MCP resource URI of a skill: 'skill://&lt;name&gt;/SKILL.md'.
    /// </summary>
    internal static string BuildResourceUri(string skillName) {
      return ResourceUriScheme + Uri.EscapeDataString(skillName) + ResourceUriSuffix;
    }

    /// <summary>
    /// Extracts the skill name from a skill resource URI ('skill://&lt;name&gt;' or 'skill://&lt;name&gt;/SKILL.md').
    /// </summary>
    internal static bool TryParseResourceUri(string resourceUri, out string skillName) {

      skillName = null;

      if (string.IsNullOrWhiteSpace(resourceUri)) {
        return false;
      }

      if (!resourceUri.StartsWith(ResourceUriScheme, StringComparison.OrdinalIgnoreCase)) {
        return false;
      }

      string path = resourceUri.Substring(ResourceUriScheme.Length);

      if (path.EndsWith(ResourceUriSuffix, StringComparison.OrdinalIgnoreCase)) {
        path = path.Substring(0, path.Length - ResourceUriSuffix.Length);
      }

      path = path.TrimEnd('/');

      if (path.Length == 0 || path.IndexOf('/') >= 0) {
        return false;
      }

      skillName = Uri.UnescapeDataString(path);

      return true;
    }

  }

}
