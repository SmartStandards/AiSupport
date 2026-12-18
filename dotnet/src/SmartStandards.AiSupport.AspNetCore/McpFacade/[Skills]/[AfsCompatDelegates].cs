
namespace AI.SmartStandards {

  /// <summary>
  /// Signature-compatible with 'IAfsRepository.ContentOperationComplete' (AbstractFileSystem), so that the method of a
  /// repository can be passed directly as method group - without forcing a dependency on the AbstractFileSystem packages.
  /// Releases the lock of a not yet completed content access operation.
  /// </summary>
  /// <param name="contentPushOrPullOtp">The one-time password which should be revoked.</param>
  public delegate void AfsCompatibleContentOperationCompleteDelegate(string contentPushOrPullOtp);

  /// <summary>
  /// Signature-compatible with 'IAfsRepository.ListAllFiles' (AbstractFileSystem), so that the method of a repository
  /// can be passed directly as method group - without forcing a dependency on the AbstractFileSystem packages.
  /// Lists all files, processes sorting and paging and returns the keys of that files.
  /// </summary>
  /// <param name="sortingAttributeName">Can contain the prefix '^' for descending order.</param>
  /// <param name="limit">Maximum number of returned file keys.</param>
  /// <param name="skip">Number of file keys to skip (paging).</param>
  public delegate string[] AfsCompatibleListAllFilesDelegate(string sortingAttributeName, int limit = 100, int skip = 0);

  /// <summary>
  /// Signature-compatible with 'IAfsRepository.TryBeginPullFileContent' (AbstractFileSystem), so that the method of a
  /// repository can be passed directly as method group - without forcing a dependency on the AbstractFileSystem packages.
  /// Initiates the content access operation to load the contents of a file.
  /// </summary>
  /// <param name="fileKey">The key of the file to be accessed.</param>
  /// <param name="contentType">Returns the content type (MIME type) of the file.</param>
  /// <param name="contentSizeBytes">Returns the size (number of bytes) of the file content.</param>
  /// <param name="contentPullOtp">Returns a one-time password for calling 'TryPullFileContent'.</param>
  /// <returns>True on success, false if not permitted, not existing or locked.</returns>
  public delegate bool AfsCompatibleTryBeginPullFileContentDelegate(
    string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp
  );

  /// <summary>
  /// Signature-compatible with 'IAfsRepository.TryPullFileContent' (AbstractFileSystem), so that the method of a
  /// repository can be passed directly as method group - without forcing a dependency on the AbstractFileSystem packages.
  /// Pulls a block of bytes from the file which is addressed via the one-time password.
  /// </summary>
  /// <param name="contentPullOtp">The current one-time password (a new one is assigned if 'willContinuePull' is true).</param>
  /// <param name="content">Returns the retrieved block of content.</param>
  /// <param name="willContinuePull">False completes the content access operation automatically.</param>
  /// <param name="byteOffset">Start position (0-based) of the requested block.</param>
  /// <param name="byteCount">Number of bytes to request.</param>
  /// <returns>False if the one-time password has expired or was already used.</returns>
  public delegate bool AfsCompatibleTryPullFileContentDelegate(
    ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount
  );

}
