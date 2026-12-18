using System;
using System.Collections.Generic;
using System.Text;

namespace AI.SmartStandards {

  /// <summary>
  /// Minimal, dependency-free parser for the YAML front matter header of skill files ('---' / 'name: ...' /
  /// 'description: ...' / '---'). Only top-level scalar keys are evaluated; folded ('&gt;') and literal ('|')
  /// block scalars as well as indented continuation lines are supported. The header may be truncated
  /// (sources only read the first characters of a skill to extract it).
  /// </summary>
  internal static class SkillFrontMatter {

    /// <summary>
    /// Conventional file name of a skill within its folder.
    /// </summary>
    internal const string SkillFileName = "SKILL.md";

    /// <summary>
    /// Number of characters which are sufficient to extract the front matter header of a skill.
    /// </summary>
    internal const int HeaderCharacterCount = 2000;

    /// <summary>
    /// Parses the front matter of the given skill text (or of its beginning).
    /// Returns false (and empty values) if the text does not start with a front matter header.
    /// </summary>
    internal static bool TryParse(string text, out string name, out string description) {

      name = string.Empty;
      description = string.Empty;

      if (text == null) {
        return false;
      }

      string normalized = text.Replace("\r\n", "\n").TrimStart('\uFEFF');

      if (!normalized.StartsWith("---\n", StringComparison.Ordinal)) {
        return false;
      }

      // A missing closing marker is tolerated, because the header may have been truncated.
      string frontMatter;
      int endIndex = normalized.IndexOf("\n---", 3, StringComparison.Ordinal);

      if (endIndex < 0) {
        frontMatter = normalized.Substring(4);
      } else if (endIndex <= 4) {
        frontMatter = string.Empty;
      } else {
        frontMatter = normalized.Substring(4, endIndex - 4);
      }

      Dictionary<string, string> values = ParseTopLevelScalars(frontMatter.Split('\n'));
      string value;

      if (values.TryGetValue("name", out value)) {
        name = value;
      }

      if (values.TryGetValue("description", out value)) {
        description = value;
      }

      return true;
    }

    /// <summary>
    /// Extracts the description from a value which is either a skill header (front matter) or already
    /// a plain description text.
    /// </summary>
    internal static string ExtractDescription(string headerOrDescription) {

      if (headerOrDescription == null) {
        return null;
      }

      string name;
      string description;

      if (TryParse(headerOrDescription, out name, out description)) {
        return description;
      }

      return headerOrDescription.TrimStart('\uFEFF').Trim();
    }

    /// <summary>
    /// Derives a skill name from a path or file key (separators '/' and '\'): the parent folder name
    /// for 'SKILL.md', otherwise the file name without extension.
    /// </summary>
    internal static string DeriveNameFromPath(string path) {

      if (string.IsNullOrWhiteSpace(path)) {
        return string.Empty;
      }

      string[] segments = path.Split(new char[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);

      if (segments.Length == 0) {
        return string.Empty;
      }

      string fileName = segments[segments.Length - 1];

      if (string.Equals(fileName, SkillFileName, StringComparison.OrdinalIgnoreCase)) {

        if (segments.Length > 1) {
          return segments[segments.Length - 2];
        }

        return string.Empty;
      }

      int extensionIndex = fileName.LastIndexOf('.');

      if (extensionIndex > 0) {
        return fileName.Substring(0, extensionIndex);
      }

      return fileName;
    }

    /// <summary>
    /// Returns true if the given path or file key addresses a file named 'SKILL.md'.
    /// </summary>
    internal static bool IsSkillFilePath(string path) {

      if (string.IsNullOrWhiteSpace(path)) {
        return false;
      }

      string trimmed = path.TrimEnd('/', '\\');
      int separatorIndex = trimmed.LastIndexOfAny(new char[] { '/', '\\' });
      string fileName = trimmed.Substring(separatorIndex + 1);

      return string.Equals(fileName, SkillFileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Decodes UTF-8 bytes (a BOM is removed).
    /// </summary>
    internal static string DecodeUtf8(byte[] content) {

      if (content == null || content.Length == 0) {
        return string.Empty;
      }

      return Encoding.UTF8.GetString(content).TrimStart('\uFEFF');
    }

    private static Dictionary<string, string> ParseTopLevelScalars(string[] lines) {

      Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      int index = 0;

      while (index < lines.Length) {

        string line = lines[index];
        index++;

        bool isTopLevel = (line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#');
        int colonIndex = line.IndexOf(':');

        if (!isTopLevel || colonIndex <= 0) {
          continue;
        }

        string key = line.Substring(0, colonIndex).Trim();
        string rawValue = line.Substring(colonIndex + 1).Trim();

        // Collect the indented lines belonging to this key (block scalar or continuation).
        List<string> continuationLines = new List<string>();

        while (index < lines.Length) {

          string nextLine = lines[index];
          bool isContinuation = (nextLine.Length == 0 || char.IsWhiteSpace(nextLine[0]));

          if (!isContinuation) {
            break;
          }

          continuationLines.Add(nextLine.Trim());
          index++;
        }

        string value;

        if (rawValue.StartsWith("|", StringComparison.Ordinal)) {
          value = string.Join("\n", continuationLines).Trim();
        } else if (rawValue.StartsWith(">", StringComparison.Ordinal)) {
          value = JoinFolded(continuationLines);
        } else {

          List<string> parts = new List<string>();
          parts.Add(rawValue);
          parts.AddRange(continuationLines);
          value = Unquote(JoinFolded(parts));
        }

        if (!values.ContainsKey(key)) {
          values.Add(key, value);
        }

      }

      return values;
    }

    private static string JoinFolded(List<string> lines) {

      StringBuilder builder = new StringBuilder();

      foreach (string line in lines) {

        if (line.Length == 0) {
          continue;
        }

        if (builder.Length > 0) {
          builder.Append(' ');
        }

        builder.Append(line);
      }

      return builder.ToString();
    }

    private static string Unquote(string value) {

      if (value.Length >= 2) {

        bool doubleQuoted = (value.StartsWith("\"", StringComparison.Ordinal) && value.EndsWith("\"", StringComparison.Ordinal));
        bool singleQuoted = (value.StartsWith("'", StringComparison.Ordinal) && value.EndsWith("'", StringComparison.Ordinal));

        if (doubleQuoted || singleQuoted) {
          return value.Substring(1, value.Length - 2);
        }

      }

      return value;
    }

  }

}
