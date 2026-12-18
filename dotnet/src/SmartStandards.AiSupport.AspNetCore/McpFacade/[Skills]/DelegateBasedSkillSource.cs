using System;
using System.Collections.Generic;

namespace AI.SmartStandards {

  /// <summary>
  /// Provides skills via delegates, with an in-memory cache for the skill names, descriptions and contents.
  /// Two flavors are supported:
  /// 1) generic: a skill name listing, a header (or description) reader and a content reader per skill name;
  /// 2) AbstractFileSystem: four delegates which are signature-compatible with the corresponding methods of
  ///    'IAfsRepository' ('ListAllFiles', 'TryBeginPullFileContent', 'TryPullFileContent', 'ContentOperationComplete'),
  ///    so that the methods of any AFS repository (e.g. a Git connection) can be passed as method groups.
  /// </summary>
  /// <remarks>
  /// AFS is supported as "weak reference" only: the delegate types mirror the 'IAfsRepository' signatures, but this
  /// package does NOT reference AbstractFileSystem, so no dependency is forced upon the consumers. Changes of the
  /// 'IAfsRepository' signatures must therefore be mirrored in the 'AfsCompatible...Delegate' types manually.
  /// </remarks>
  public partial class DelegateBasedSkillSource : ISkillSource {

    private readonly Func<string[]> _SkillNamesGetter;
    private readonly Func<string, string> _SkillHeaderGetter;
    private readonly Func<string, string> _SkillContentGetter;
    private readonly TimeSpan _CachingDuration;

    private readonly object _SyncRoot = new object();
    private string[] _CachedSkillNames;
    private DateTime _CachedSkillNamesExpiryUtc = DateTime.MinValue;
    private readonly Dictionary<string, KeyValuePair<DateTime, string>> _CachedDescriptions = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, KeyValuePair<DateTime, string>> _CachedContents = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates a skill source based on generic delegates.
    /// </summary>
    /// <param name="skillNamesGetter">Returns the names of all skills.</param>
    /// <param name="skillHeaderGetter">
    /// Returns the header of the given skill - either the front matter (or simply the beginning of the skill file,
    /// from which the front matter is extracted) or the plain description text. Null for unknown skills.
    /// </param>
    /// <param name="skillContentGetter">Returns the complete content of the given skill (null for unknown skills).</param>
    /// <param name="inMemoryCachingMinutes">Duration for caching all retrieved values (0 = no caching).</param>
    public DelegateBasedSkillSource(
      Func<string[]> skillNamesGetter,
      Func<string, string> skillHeaderGetter,
      Func<string, string> skillContentGetter,
      int inMemoryCachingMinutes = 5
    ) {

      if (skillNamesGetter == null) {
        throw new ArgumentNullException(nameof(skillNamesGetter));
      }

      if (skillHeaderGetter == null) {
        throw new ArgumentNullException(nameof(skillHeaderGetter));
      }

      if (skillContentGetter == null) {
        throw new ArgumentNullException(nameof(skillContentGetter));
      }

      if (inMemoryCachingMinutes < 0) {
        throw new ArgumentOutOfRangeException(nameof(inMemoryCachingMinutes), "The caching duration must not be negative.");
      }

      _SkillNamesGetter = skillNamesGetter;
      _SkillHeaderGetter = skillHeaderGetter;
      _SkillContentGetter = skillContentGetter;
      _CachingDuration = TimeSpan.FromMinutes(inMemoryCachingMinutes);
    }

    /// <summary>
    /// Creates a skill source based on delegates which are signature-compatible with 'IAfsRepository', for example:
    /// <code>
    /// new DelegateBasedSkillSource(
    ///   repository.ListAllFiles, repository.TryBeginPullFileContent,
    ///   repository.TryPullFileContent, repository.ContentOperationComplete
    /// )
    /// </code>
    /// Every file named 'SKILL.md' is a skill, named after its parent folder. To extract the description,
    /// only the first 2000 bytes of a skill file are pulled.
    /// </summary>
    /// <param name="listAllFiles">'IAfsRepository.ListAllFiles'</param>
    /// <param name="tryBeginPullFileContent">'IAfsRepository.TryBeginPullFileContent'</param>
    /// <param name="tryPullFileContent">'IAfsRepository.TryPullFileContent'</param>
    /// <param name="contentOperationComplete">'IAfsRepository.ContentOperationComplete'</param>
    /// <param name="inMemoryCachingMinutes">Duration for caching all retrieved values (0 = no caching).</param>
    public DelegateBasedSkillSource(
      AfsCompatibleListAllFilesDelegate listAllFiles,
      AfsCompatibleTryBeginPullFileContentDelegate tryBeginPullFileContent,
      AfsCompatibleTryPullFileContentDelegate tryPullFileContent,
      AfsCompatibleContentOperationCompleteDelegate contentOperationComplete,
      int inMemoryCachingMinutes = 10
    ) : this(
      new AfsSkillFileAccessor(listAllFiles, tryBeginPullFileContent, tryPullFileContent, contentOperationComplete),
      inMemoryCachingMinutes
    ) {
    }

    private DelegateBasedSkillSource(AfsSkillFileAccessor accessor, int inMemoryCachingMinutes) : this(
      accessor.ListSkillNames, accessor.ReadSkillHeader, accessor.ReadSkillContent, inMemoryCachingMinutes
    ) {
    }

    /// <summary>
    /// Returns the (cached) names of all skills.
    /// </summary>
    public string[] GetSkillNames() {

      DateTime nowUtc = DateTime.UtcNow;

      lock (_SyncRoot) {

        if (_CachedSkillNames != null && nowUtc < _CachedSkillNamesExpiryUtc) {
          return (string[])_CachedSkillNames.Clone();
        }

      }

      // The delegate is invoked outside of the lock, so that a slow source does not block cached reads.
      string[] skillNames = _SkillNamesGetter.Invoke();

      if (skillNames == null) {
        skillNames = new string[0];
      }

      lock (_SyncRoot) {
        _CachedSkillNames = (string[])skillNames.Clone();
        _CachedSkillNamesExpiryUtc = nowUtc.Add(_CachingDuration);
      }

      return skillNames;
    }

    /// <summary>
    /// Returns the (cached) description of the given skill, extracted from the header delivered by the delegate.
    /// </summary>
    public string GetSkillDescription(string skillName) {

      if (string.IsNullOrWhiteSpace(skillName)) {
        return null;
      }

      return this.GetCachedValue(
        _CachedDescriptions, skillName,
        (name) => SkillFrontMatter.ExtractDescription(_SkillHeaderGetter.Invoke(name))
      );
    }

    /// <summary>
    /// Returns the (cached) complete content of the given skill.
    /// </summary>
    public string GetSkillContent(string skillName) {

      if (string.IsNullOrWhiteSpace(skillName)) {
        return null;
      }

      return this.GetCachedValue(_CachedContents, skillName, _SkillContentGetter);
    }

    /// <summary>
    /// Discards all cached values, so that the next access invokes the delegates again.
    /// </summary>
    public void InvalidateCache() {

      lock (_SyncRoot) {
        _CachedSkillNames = null;
        _CachedSkillNamesExpiryUtc = DateTime.MinValue;
        _CachedDescriptions.Clear();
        _CachedContents.Clear();
      }

    }

    private string GetCachedValue(
      Dictionary<string, KeyValuePair<DateTime, string>> cache, string skillName, Func<string, string> loader
    ) {

      DateTime nowUtc = DateTime.UtcNow;
      KeyValuePair<DateTime, string> entry;

      lock (_SyncRoot) {

        if (cache.TryGetValue(skillName, out entry) && nowUtc < entry.Key) {
          return entry.Value;
        }

      }

      string value = loader.Invoke(skillName);

      // Unknown skills (null) are not cached, so that new skills become visible without waiting for the expiry.
      if (value != null && _CachingDuration > TimeSpan.Zero) {

        lock (_SyncRoot) {
          cache[skillName] = new KeyValuePair<DateTime, string>(nowUtc.Add(_CachingDuration), value);
        }

      }

      return value;
    }

  }

}
