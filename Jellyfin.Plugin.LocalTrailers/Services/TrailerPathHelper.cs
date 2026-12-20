using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Resolves Jellyfin-compatible local trailer paths and places converted files atomically.
/// </summary>
public static class TrailerPathHelper
{
    private const int CopyBufferSize = 81920;

    /// <summary>
    /// Returns the trailers subdirectory path for a media folder.
    /// </summary>
    /// <param name="mediaFolderPath">Path to the movie, series, or season folder.</param>
    /// <returns>The <c>trailers</c> subdirectory path.</returns>
    public static string GetTrailersDirectory(string mediaFolderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaFolderPath);
        return Path.Combine(mediaFolderPath, "trailers");
    }

    /// <summary>
    /// Returns the Jellyfin trailer file path for a 1-based trailer index.
    /// </summary>
    /// <param name="mediaFolderPath">Path to the movie, series, or season folder.</param>
    /// <param name="index">1-based trailer index.</param>
    /// <returns>The target <c>.mkv</c> file path inside the <c>trailers</c> directory.</returns>
    public static string GetTrailerFilePath(string mediaFolderPath, int index)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(index, 1);

        var trailersDir = GetTrailersDirectory(mediaFolderPath);
        var fileName = index == 1
            ? "Trailer.mkv"
            : $"Trailer ({index.ToString(CultureInfo.InvariantCulture)}).mkv";

        return Path.Combine(trailersDir, fileName);
    }

    /// <summary>
    /// Atomically places <paramref name="sourceTempPath"/> at <paramref name="targetPath"/>,
    /// creating the target directory if needed and removing the source temporary file.
    /// </summary>
    /// <param name="sourceTempPath">Path to the completed temporary file.</param>
    /// <param name="targetPath">Final destination file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous placement operation.</returns>
    public static async Task AtomicPlaceFileAsync(
        string sourceTempPath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTempPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        var fullSourcePath = Path.GetFullPath(sourceTempPath);
        var fullTargetPath = Path.GetFullPath(targetPath);
        var targetDir = Path.GetDirectoryName(fullTargetPath);

        if (string.IsNullOrEmpty(targetDir))
        {
            throw new ArgumentException("Target path must include a parent directory.", nameof(targetPath));
        }

        Directory.CreateDirectory(targetDir);

        var sourceDir = Path.GetDirectoryName(fullSourcePath);
        if (!string.IsNullOrEmpty(sourceDir) && string.Equals(sourceDir, targetDir, StringComparison.Ordinal))
        {
            try
            {
                File.Move(fullSourcePath, fullTargetPath, overwrite: true);
                return;
            }
            catch (IOException)
            {
                // Fall back to sibling temp copy-and-move if direct same-directory move fails.
            }
        }

        var uniqueSuffix = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        var siblingTemp = Path.Combine(targetDir, $".{Path.GetFileName(fullTargetPath)}.{uniqueSuffix}.tmp");

        try
        {
            var sourceStream = new FileStream(
                fullSourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                CopyBufferSize,
                useAsync: true);
            await using (sourceStream.ConfigureAwait(false))
            {
                var destinationStream = new FileStream(
                    siblingTemp,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    CopyBufferSize,
                    useAsync: true);
                await using (destinationStream.ConfigureAwait(false))
                {
                    await sourceStream.CopyToAsync(destinationStream, CopyBufferSize, cancellationToken).ConfigureAwait(false);
                    await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            File.Move(siblingTemp, fullTargetPath, overwrite: true);
            TryDeleteFile(fullSourcePath);
        }
        finally
        {
            TryDeleteFile(siblingTemp);
        }
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
