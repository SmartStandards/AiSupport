using System;
using System.Collections.Generic;

namespace AI.SmartStandards {

  public partial class DelegateBasedSkillSource {

    /// <summary>
    /// Maps skill names to the file keys of an AFS-compatible repository and pulls the skill files
    /// via the 'IAfsRepository'-compatible delegates (no dependency to AbstractFileSystem).
    /// </summary>
    private sealed class AfsSkillFileAccessor {

      // Equals 'AfsWellknownAttributeNames.FileFullName' (AbstractFileSystem) - supported by every AFS repository.
      private const string _SortingAttributeName = "FileFullName";

      private const int _PageSize = 100;

      // Protection against repositories which ignore the paging parameters.
      private const int _MaximumPageCount = 1000;

      private readonly AfsCompatibleListAllFilesDelegate _ListAllFiles;
      private readonly AfsCompatibleTryBeginPullFileContentDelegate _TryBeginPullFileContent;
      private readonly AfsCompatibleTryPullFileContentDelegate _TryPullFileContent;
      private readonly AfsCompatibleContentOperationCompleteDelegate _ContentOperationComplete;

      private readonly object _SyncRoot = new object();
      private Dictionary<string, string> _FileKeysBySkillName = null;

      public AfsSkillFileAccessor(
        AfsCompatibleListAllFilesDelegate listAllFiles,
        AfsCompatibleTryBeginPullFileContentDelegate tryBeginPullFileContent,
        AfsCompatibleTryPullFileContentDelegate tryPullFileContent,
        AfsCompatibleContentOperationCompleteDelegate contentOperationComplete
      ) {

        if (listAllFiles == null) {
          throw new ArgumentNullException(nameof(listAllFiles));
        }

        if (tryBeginPullFileContent == null) {
          throw new ArgumentNullException(nameof(tryBeginPullFileContent));
        }

        if (tryPullFileContent == null) {
          throw new ArgumentNullException(nameof(tryPullFileContent));
        }

        if (contentOperationComplete == null) {
          throw new ArgumentNullException(nameof(contentOperationComplete));
        }

        _ListAllFiles = listAllFiles;
        _TryBeginPullFileContent = tryBeginPullFileContent;
        _TryPullFileContent = tryPullFileContent;
        _ContentOperationComplete = contentOperationComplete;
      }

      /// <summary>
      /// Lists all files (paged), selects the 'SKILL.md' files and refreshes the name-to-file-key mapping.
      /// </summary>
      public string[] ListSkillNames() {

        List<string> skillNames = new List<string>();
        Dictionary<string, string> fileKeysBySkillName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int pageIndex = 0; pageIndex < _MaximumPageCount; pageIndex++) {

          string[] fileKeys = _ListAllFiles.Invoke(_SortingAttributeName, _PageSize, pageIndex * _PageSize);

          if (fileKeys == null || fileKeys.Length == 0) {
            break;
          }

          foreach (string fileKey in fileKeys) {

            if (!SkillFrontMatter.IsSkillFilePath(fileKey)) {
              continue;
            }

            string skillName = SkillFrontMatter.DeriveNameFromPath(fileKey);

            // First occurrence wins (the listing is sorted by the full file name).
            if (string.IsNullOrWhiteSpace(skillName) || fileKeysBySkillName.ContainsKey(skillName)) {
              continue;
            }

            fileKeysBySkillName.Add(skillName, fileKey);
            skillNames.Add(skillName);
          }

          if (fileKeys.Length < _PageSize) {
            break;
          }

        }

        lock (_SyncRoot) {
          _FileKeysBySkillName = fileKeysBySkillName;
        }

        return skillNames.ToArray();
      }

      /// <summary>
      /// Pulls the first bytes of the given skill file, which are sufficient to extract its header.
      /// </summary>
      public string ReadSkillHeader(string skillName) {

        string fileKey = this.ResolveFileKey(skillName);

        if (fileKey == null) {
          return null;
        }

        return this.PullText(fileKey, SkillFrontMatter.HeaderCharacterCount);
      }

      /// <summary>
      /// Pulls the complete content of the given skill file.
      /// </summary>
      public string ReadSkillContent(string skillName) {

        string fileKey = this.ResolveFileKey(skillName);

        if (fileKey == null) {
          return null;
        }

        return this.PullText(fileKey, -1);
      }

      private string ResolveFileKey(string skillName) {

        Dictionary<string, string> fileKeysBySkillName;

        lock (_SyncRoot) {
          fileKeysBySkillName = _FileKeysBySkillName;
        }

        // The mapping is built lazily if the skill names were not listed yet. Afterwards it is only refreshed
        // together with the (cached) skill name listing, so that unknown names cannot trigger repeated listings.
        if (fileKeysBySkillName == null) {
          this.ListSkillNames();

          lock (_SyncRoot) {
            fileKeysBySkillName = _FileKeysBySkillName;
          }

        }

        string fileKey;

        if (fileKeysBySkillName.TryGetValue(skillName, out fileKey)) {
          return fileKey;
        }

        return null;
      }

      /// <summary>
      /// Pulls the content of a file (completely or limited to the given number of bytes) and decodes it as UTF-8.
      /// The content access operation is always completed (released).
      /// </summary>
      private string PullText(string fileKey, long maximumByteCount) {

        string contentType;
        long contentSizeBytes;
        string contentPullOtp;

        if (!_TryBeginPullFileContent.Invoke(fileKey, out contentType, out contentSizeBytes, out contentPullOtp)) {
          return null;
        }

        bool completedByPull = false;

        try {

          if (contentSizeBytes <= 0) {
            return string.Empty;
          }

          long byteCount = contentSizeBytes;

          if (maximumByteCount >= 0 && byteCount > maximumByteCount) {
            byteCount = maximumByteCount;
          }

          byte[] content;

          // 'willContinuePull = false' completes the content access operation implicitly.
          if (!_TryPullFileContent.Invoke(ref contentPullOtp, out content, false, 0, byteCount)) {
            return null;
          }

          completedByPull = true;

          return SkillFrontMatter.DecodeUtf8(content);
        } finally {

          if (!completedByPull) {
            _ContentOperationComplete.Invoke(contentPullOtp);
          }

        }

      }

    }

  }

}
