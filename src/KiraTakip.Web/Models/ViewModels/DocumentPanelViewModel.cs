using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class DocumentPanelViewModel
{
    public DocumentOwnerType OwnerType { get; set; }
    public int OwnerId { get; set; }
    public List<DocumentTypeDto> DocumentTypes { get; set; } = [];
    public List<DocumentDto> Documents { get; set; } = [];
    public bool CanEdit { get; set; }
}

public sealed record DocumentUploadFormModel(
    DocumentOwnerType OwnerType,
    int OwnerId,
    int DocumentTypeId,
    int? ReplaceDocumentId,
    string Accept,
    string AllowedExtensions,
    int MaxSizeMb);
