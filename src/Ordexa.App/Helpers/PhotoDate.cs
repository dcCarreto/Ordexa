using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using Ordexa.Core;

namespace Ordexa.App;

internal static class PhotoDate
{
    /// <summary>When a photo was taken (its EXIF date); the last-modified date for other files and photos without one.</summary>
    public static DateTime Of(FileItem file)
    {
        if (file.Category != FileCategory.Images || FileItem.IsOnlineOnly(file.FullPath)) // reading a cloud-only photo would download it
            return file.LastModified;
        try
        {
            using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            if (frame.Metadata is BitmapMetadata { DateTaken: { } taken } && DateTime.TryParse(taken, CultureInfo.CurrentCulture, out var date))
                return date;
        }
        catch (Exception)
        {
            // RAW formats without a Windows codec, damaged files, no metadata support: fall back to the file date
        }
        return file.LastModified;
    }

    /// <summary>"root\2024\03" for a photo taken in March 2024.</summary>
    public static string Folder(string root, DateTime date) =>
        Path.Combine(root, date.ToString("yyyy", CultureInfo.InvariantCulture), date.ToString("MM", CultureInfo.InvariantCulture));
}
