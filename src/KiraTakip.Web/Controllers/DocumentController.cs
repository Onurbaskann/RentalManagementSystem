using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("Document")]
public class DocumentController(IDocumentService documentService) : Controller
{
    [HttpGet("Download/{id}")]
    public async Task<IActionResult> Download(int id)
    {
        var result = await documentService.DownloadAsync(new DownloadDocumentInput(id));

        return File(result.Content, result.Metadata.MimeType, result.Metadata.FileName);
    }

    [HttpPost("Upload")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Upload(DocumentUploadViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            var message = ModelState.Values
                .SelectMany(value => value.Errors)
                .Select(error => error.ErrorMessage)
                .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error))
                ?? "Belge bilgileri geçersiz.";
            throw new BusinessException(message);
        }

        using var memoryStream = new MemoryStream();
        await viewModel.File!.CopyToAsync(memoryStream);

        await documentService.UploadAsync(new UploadDocumentInput(
            viewModel.OwnerType,
            viewModel.OwnerId,
            viewModel.DocumentTypeId,
            viewModel.File.FileName,
            viewModel.File.ContentType,
            memoryStream.ToArray(),
            viewModel.Description,
            InvalidateOld: false,
            ReplaceDocumentId: viewModel.ReplaceDocumentId));

        return RedirectToEntity(viewModel.OwnerType, viewModel.OwnerId);
    }

    [HttpPost("Delete/{id}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await documentService.DeleteAsync(new DeleteDocumentInput(id));

        return RedirectToEntity(result.OwnerType, result.OwnerId);
    }

    private IActionResult RedirectToEntity(DocumentOwnerType ownerType, int ownerId) => ownerType switch
    {
        DocumentOwnerType.Tenant => RedirectToAction(nameof(TenantController.Details), "Tenant", new { id = ownerId }),
        DocumentOwnerType.Lease => RedirectToAction(nameof(LeaseController.Details), "Lease", new { id = ownerId }),
        DocumentOwnerType.Payment => RedirectToAction(nameof(PaymentController.Details), "Payment", new { id = ownerId }),
        _ => RedirectToAction(nameof(HomeController.Index), "Home")
    };
}
