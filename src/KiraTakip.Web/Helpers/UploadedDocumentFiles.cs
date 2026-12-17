using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace KiraTakip.Web.Helpers;

public sealed record UploadedDocumentFile(int DocumentTypeId, string FileName, string ContentType, byte[] Content);

public static class UploadedDocumentFiles
{
    private const string FieldPrefix = "dosya_";

    public static async Task<List<UploadedDocumentFile>> ReadAsync(HttpRequest request)
        => request.HasFormContentType ? await ReadAsync((await request.ReadFormAsync()).Files) : [];

    public static async Task<List<UploadedDocumentFile>> ReadAsync(IFormFileCollection files)
    {
        var uploads = new List<UploadedDocumentFile>();
        foreach (var file in files)
        {
            if (file.Length == 0
                || !file.Name.StartsWith(FieldPrefix, StringComparison.Ordinal)
                || !int.TryParse(file.Name.AsSpan(FieldPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var documentTypeId))
                continue;

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            uploads.Add(new UploadedDocumentFile(documentTypeId, file.FileName, file.ContentType, stream.ToArray()));
        }

        return uploads;
    }
}
