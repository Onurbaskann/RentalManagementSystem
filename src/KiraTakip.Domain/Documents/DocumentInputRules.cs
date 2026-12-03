using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Documents;

public static class DocumentInputRules
{
    public const int FileNameMaxLength = 255;
    public const int MimeTypeMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    public static bool IsContentProvided(byte[]? content) => content is { Length: > 0 };

    public static string StoredFileName(string? fileName) => Path.GetFileName(fileName ?? string.Empty);

    public static bool IsValidFileName(string? fileName)
        => FieldRules.IsWithinMaxLength(StoredFileName(fileName), FileNameMaxLength);

    public static bool IsValidMimeType(string? mimeType)
        => FieldRules.IsWithinMaxLength(mimeType, MimeTypeMaxLength);

    public static bool IsValidDescription(string? description)
        => FieldRules.IsWithinMaxLength(description, DescriptionMaxLength);
}
