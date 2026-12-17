using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.DocumentType;

namespace KiraTakip.Web.Models.ViewModels;

public sealed record PaymentDetailsViewModel(
    PaymentDetailDto Payment,
    List<DocumentDto> Documents,
    List<DocumentTypeDto> DocumentTypes);
