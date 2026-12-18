using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AI.SmartStandards {

  /// <summary>
  /// Provides the skills of an Agent Skills directory (e.g. 'C:\...\.agents\skills'), which contains one folder
  /// per skill ('&lt;skill-name&gt;\SKILL.md'). If the directory itself contains a 'SKILL.md', it is provided as
  /// single skill (named after the directory). The skill name is the folder name (Agent Skills convention).
  /// The file system is read on every access (no caching), so changes are visible immediately.
  /// </summary>
  public class AgentSkillsDirectorySource : ISkillSource {

    private readonly string _DirectoryFullName;

    /// <summary>
    /// Creates a source for the given Agent Skills directory. A directory which does not exist (yet)
    /// simply provides no skills.
    /// </summary>
    /// <param name="directory">Local or UNC path of the directory containing the skill folders.</param>
    public AgentSkillsDirectorySource(string directory) {

      if (string.IsNullOrWhiteSpace(directory)) {
        throw new ArgumentException("The skills directory must not be empty.", nameof(directory));
      }

      _DirectoryFullName = Path.GetFullPath(Environment.ExpandEnvironmentVariables(directory));
    }

    /// <summary>
    /// Full name of the directory containing the skill folders.
    /// </summary>
    public string DirectoryFullName {
      get {
        return _DirectoryFullName;
      }
    }

    /// <summary>
    /// Returns the names of all skill folders containing a 'SKILL.md'.
    /// </summary>
    public string[] GetSkillNames() {

      List<string> names = new List<string>();

      if (!Directory.Exists(_DirectoryFullName)) {
        return names.ToArray();
      }

      if (File.Exists(Path.Combine(_DirectoryFullName, SkillFrontMatter.SkillFileName))) {
        names.Add(Path.GetFileName(_DirectoryFullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        return names.ToArray();
      }

      string[] skillDirectories = Directory.GetDirectories(_DirectoryFullName);
      Array.Sort(skillDirectories, StringComparer.OrdinalIgnoreCase);

      foreach (string skillDirectory in skillDirectories) {

        if (File.Exists(Path.Combine(skillDirectory, SkillFrontMatter.SkillFileName))) {
          names.Add(Path.GetFileName(skillDirectory));
        }

      }

      return names.ToArray();
    }

    /// <summary>
    /// Reads the first characters of the skill file and returns the description of its front matter header.
    /// </summary>
    public string GetSkillDescription(string skillName) {

      string fileFullName = this.ResolveSkillFile(skillName);

      if (fileFullName == null) {
        return null;
      }

      char[] buffer = new char[SkillFrontMatter.HeaderCharacterCount];
      int charCount;

      using (StreamReader reader = new StreamReader(fileFullName, Encoding.UTF8, true)) {
        charCount = reader.ReadBlock(buffer, 0, buffer.Length);
      }

      string name;
      string description;
      SkillFrontMatter.TryParse(new string(buffer, 0, charCount), out name, out description);

      return description;
    }

    /// <summary>
    /// Returns the complete content of the skill file.
    /// </summary>
    public string GetSkillContent(string skillName) {

      string fileFullName = this.ResolveSkillFile(skillName);

      if (fileFullName == null) {
        return null;
      }

      return File.ReadAllText(fileFullName, Encoding.UTF8).TrimStart('\uFEFF');
    }

    /// <summary>
    /// Resolves the 'SKILL.md' of the given skill. Returns null for unknown skills and for names which
    /// could escape the directory (path traversal).
    /// </summary>
    private string ResolveSkillFile(string skillName) {

      if (string.IsNullOrWhiteSpace(skillName)) {
        return null;
      }

      bool containsInvalidCharacters = (
        skillName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || skillName == "." || skillName == ".."
      );

      if (containsInvalidCharacters) {
        return null;
      }

      string rootSkillFile = Path.Combine(_DirectoryFullName, SkillFrontMatter.SkillFileName);

      if (File.Exists(rootSkillFile)) {

        string rootName = Path.GetFileName(_DirectoryFullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (string.Equals(rootName, skillName, StringComparison.OrdinalIgnoreCase)) {
          return rootSkillFile;
        }

        return null;
      }

      string fileFullName = Path.Combine(_DirectoryFullName, skillName, SkillFrontMatter.SkillFileName);

      if (!File.Exists(fileFullName)) {
        return null;
      }

      return fileFullName;
    }

  }

}
