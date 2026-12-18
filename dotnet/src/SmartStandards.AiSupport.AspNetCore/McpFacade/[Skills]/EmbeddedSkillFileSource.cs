using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace AI.SmartStandards {

  /// <summary>
  /// Provides skills which are embedded as resources ('EmbeddedResource') into an assembly below the given
  /// resource namespace (e.g. 'MyNamespace.SkillFiles'). Supported layouts:
  /// - Agent Skills folders: '&lt;namespace&gt;.&lt;skill_folder&gt;.SKILL.md' (further files of such a folder are not skills),
  /// - flat skill files: '&lt;namespace&gt;.&lt;skill-name&gt;.md'.
  /// Because MSBuild replaces some characters of folder names (e.g. '-' becomes '_') within manifest resource names,
  /// the 'name' of the front matter header takes precedence over the name derived from the resource name.
  /// The index is built once on construction, the content is read on demand.
  /// </summary>
  public class EmbeddedSkillFileSource : ISkillSource {

    private const string _SkillFileSuffix = "." + SkillFrontMatter.SkillFileName;
    private const string _MarkdownSuffix = ".md";

    private readonly Assembly _Assembly;
    private readonly string _ResourceNamespace;
    private readonly List<string> _SkillNames = new List<string>();
    private readonly Dictionary<string, string> _ResourceNamesBySkillName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _DescriptionsBySkillName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates a source for the skill files embedded into the given assembly below the given resource namespace.
    /// </summary>
    /// <param name="assembly">The assembly containing the embedded skill files (e.g. 'Assembly.GetExecutingAssembly()').</param>
    /// <param name="resourceNamespace">The manifest resource name prefix of the skill files (e.g. 'MyNamespace.SkillFiles').</param>
    public EmbeddedSkillFileSource(Assembly assembly, string resourceNamespace) {

      if (assembly == null) {
        throw new ArgumentNullException(nameof(assembly));
      }

      if (string.IsNullOrWhiteSpace(resourceNamespace)) {
        throw new ArgumentException("The resource namespace must not be empty.", nameof(resourceNamespace));
      }

      _Assembly = assembly;
      _ResourceNamespace = resourceNamespace.Trim().TrimEnd('.');

      this.BuildIndex();
    }

    /// <summary>
    /// The manifest resource name prefix of the skill files.
    /// </summary>
    public string ResourceNamespace {
      get {
        return _ResourceNamespace;
      }
    }

    /// <summary>
    /// Returns the names of all embedded skills.
    /// </summary>
    public string[] GetSkillNames() {
      return _SkillNames.ToArray();
    }

    /// <summary>
    /// Returns the description of the front matter header of the given skill.
    /// </summary>
    public string GetSkillDescription(string skillName) {

      string description;

      if (skillName == null || !_DescriptionsBySkillName.TryGetValue(skillName, out description)) {
        return null;
      }

      return description;
    }

    /// <summary>
    /// Returns the complete content of the given embedded skill file.
    /// </summary>
    public string GetSkillContent(string skillName) {

      string resourceName;

      if (skillName == null || !_ResourceNamesBySkillName.TryGetValue(skillName, out resourceName)) {
        return null;
      }

      return this.ReadResource(resourceName, -1);
    }

    /// <summary>
    /// Discovers the embedded skill files and reads their headers.
    /// </summary>
    private void BuildIndex() {

      string prefix = _ResourceNamespace + ".";
      string[] resourceNames = _Assembly.GetManifestResourceNames();
      Array.Sort(resourceNames, StringComparer.OrdinalIgnoreCase);

      List<string> skillFolderStems = new List<string>();
      List<KeyValuePair<string, string>> candidates = new List<KeyValuePair<string, string>>();

      // Pass 1: Agent Skills folders ('<stem>.SKILL.md').
      foreach (string resourceName in resourceNames) {

        if (!resourceName.StartsWith(prefix, StringComparison.Ordinal)) {
          continue;
        }

        string remainder = resourceName.Substring(prefix.Length);

        if (remainder.EndsWith(_SkillFileSuffix, StringComparison.OrdinalIgnoreCase)) {

          string stem = remainder.Substring(0, remainder.Length - _SkillFileSuffix.Length);
          skillFolderStems.Add(stem + ".");

          int lastDotIndex = stem.LastIndexOf('.');
          candidates.Add(new KeyValuePair<string, string>(resourceName, stem.Substring(lastDotIndex + 1)));
        } else if (string.Equals(remainder, SkillFrontMatter.SkillFileName, StringComparison.OrdinalIgnoreCase)) {
          // A single skill directly within the namespace: the name must come from the front matter.
          candidates.Add(new KeyValuePair<string, string>(resourceName, string.Empty));
        }

      }

      // Pass 2: flat skill files ('<skill-name>.md') which are not part of an Agent Skills folder.
      foreach (string resourceName in resourceNames) {

        if (!resourceName.StartsWith(prefix, StringComparison.Ordinal)) {
          continue;
        }

        string remainder = resourceName.Substring(prefix.Length);
        bool isMarkdown = remainder.EndsWith(_MarkdownSuffix, StringComparison.OrdinalIgnoreCase);
        bool isSkillFile = (
          remainder.EndsWith(_SkillFileSuffix, StringComparison.OrdinalIgnoreCase) ||
          string.Equals(remainder, SkillFrontMatter.SkillFileName, StringComparison.OrdinalIgnoreCase)
        );

        if (!isMarkdown || isSkillFile || this.IsWithinSkillFolder(remainder, skillFolderStems)) {
          continue;
        }

        candidates.Add(new KeyValuePair<string, string>(resourceName, remainder.Substring(0, remainder.Length - _MarkdownSuffix.Length)));
      }

      foreach (KeyValuePair<string, string> candidate in candidates) {
        this.AddSkill(candidate.Key, candidate.Value);
      }

    }

    private bool IsWithinSkillFolder(string remainder, List<string> skillFolderStems) {

      foreach (string stem in skillFolderStems) {

        if (remainder.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) {
          return true;
        }

      }

      return false;
    }

    private void AddSkill(string resourceName, string derivedName) {

      string header = this.ReadResource(resourceName, SkillFrontMatter.HeaderCharacterCount);
      string name;
      string description;
      SkillFrontMatter.TryParse(header, out name, out description);

      if (string.IsNullOrWhiteSpace(name)) {
        name = derivedName;
      }

      // First registration wins (deterministic, because the resource names are sorted).
      if (string.IsNullOrWhiteSpace(name) || _ResourceNamesBySkillName.ContainsKey(name)) {
        return;
      }

      _SkillNames.Add(name);
      _ResourceNamesBySkillName.Add(name, resourceName);
      _DescriptionsBySkillName.Add(name, description);
    }

    /// <summary>
    /// Reads an embedded resource as UTF-8 text (BOM detection), optionally limited to the given number of characters.
    /// </summary>
    private string ReadResource(string resourceName, int maxCharacterCount) {

      using (Stream stream = _Assembly.GetManifestResourceStream(resourceName)) {

        if (stream == null) {
          return null;
        }

        using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true)) {

          if (maxCharacterCount < 0) {
            return reader.ReadToEnd().TrimStart('\uFEFF');
          }

          char[] buffer = new char[maxCharacterCount];
          int charCount = reader.ReadBlock(buffer, 0, buffer.Length);
          return new string(buffer, 0, charCount).TrimStart('\uFEFF');
        }

      }

    }

  }

}
