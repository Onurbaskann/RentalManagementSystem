using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;
using Microsoft.AspNetCore.Http;

namespace KiraTakip.Tests.Unit.Payments;

public class PaymentValidatorParityTests
{
    private static bool HasError(KiraTakip.Infrastructure.Validation.ValidationResult result, string field)
        => !result.IsValid && result.Errors.Any(error => error.Field == field);

    private static CreatePaymentViewModel ValidCreate() => new()
    {
        ChargeId = 1,
        ChargeLineItemId = 1,
        PaymentDate = new DateTime(2026, 2, 1),
        Amount = 10m,
        PaymentChannel = PaymentChannel.Eft
    };

    [Fact]
    public void CreatePayment_MatchesRules()
    {
        var validator = new CreatePaymentViewModelValidator();
        Assert.True(validator.Validate(ValidCreate()).IsValid);

        var model = ValidCreate();
        model.PaymentDate = default;
        Assert.True(HasError(validator.Validate(model), nameof(model.PaymentDate)));

        model = ValidCreate();
        model.PaymentChannel = (PaymentChannel)999;
        Assert.True(HasError(validator.Validate(model), nameof(model.PaymentChannel)));

        foreach (int? id in new int?[] { null, 0, -1 })
        {
            model = ValidCreate();
            model.ChargeLineItemId = id;
            Assert.True(HasError(validator.Validate(model), nameof(model.ChargeLineItemId)));
        }
    }

    [Fact]
    public void RejectPayment_MatchesReasonRule()
    {
        var validator = new RejectPaymentViewModelValidator();
        foreach (var (reason, valid) in new (string?, bool)[]
                 {
                     (null, false), ("  ", false),
                     (new string('a', PaymentInputRules.RejectionReasonMaxLength), true),
                     (new string('a', PaymentInputRules.RejectionReasonMaxLength + 1), false)
                 })
        {
            var result = validator.Validate(new RejectPaymentViewModel { PaymentId = 1, Reason = reason! });
            Assert.Equal(valid, !HasError(result, "Reason"));
            Assert.Equal(valid, PaymentInputRules.IsValidRejectionReason(reason));
        }
    }

    private static IFormFile File(string name, string contentType, int length = 3)
        => new FormFile(new MemoryStream(new byte[length]), 0, length, "file", name) { Headers = new HeaderDictionary(), ContentType = contentType };

    [Fact]
    public void DocumentUpload_MatchesRules()
    {
        var validator = new DocumentUploadViewModelValidator();
        DocumentUploadViewModel Model(IFormFile? file, string? description = null) => new()
        {
            OwnerType = DocumentOwnerType.Payment,
            OwnerId = 1,
            DocumentTypeId = 1,
            File = file,
            Description = description
        };

        Assert.True(validator.Validate(Model(File("a.pdf", "application/pdf"))).IsValid);
        Assert.True(HasError(validator.Validate(Model(null)), "File"));
        Assert.True(HasError(validator.Validate(Model(File("a.pdf", "application/pdf", 0))), "File"));
        Assert.True(validator.Validate(Model(File(new string('a', DocumentInputRules.FileNameMaxLength - 4) + ".pdf", "a/b"))).IsValid);
        Assert.True(HasError(validator.Validate(Model(File(new string('a', DocumentInputRules.FileNameMaxLength - 3) + ".pdf", "a/b"))), "File"));
        Assert.True(HasError(validator.Validate(Model(File("a.pdf", new string('m', DocumentInputRules.MimeTypeMaxLength + 1)))), "File"));
        Assert.True(validator.Validate(Model(File("a.pdf", "a/b"), new string('d', DocumentInputRules.DescriptionMaxLength))).IsValid);
        Assert.True(HasError(validator.Validate(Model(File("a.pdf", "a/b"), new string('d', DocumentInputRules.DescriptionMaxLength + 1))), "Description"));
    }

    [Fact]
    public void TenantChargePaymentForm_MatchesRules()
    {
        var validator = new TenantChargePaymentFormViewModelValidator();
        TenantChargePaymentFormViewModel Model() => new()
        {
            ChargeId = 1,
            ChargeLineItemId = 1,
            Amount = 10m,
            PaymentDate = new DateTime(2026, 2, 1),
            PaymentChannel = PaymentChannel.BankTransfer,
            Receipt = File("dekont.pdf", "application/pdf")
        };

        Assert.True(validator.Validate(Model()).IsValid);

        var model = Model();
        model.ChargeLineItemId = null;
        Assert.True(HasError(validator.Validate(model), "ChargeLineItemId"));
        model = Model();
        model.PaymentDate = default;
        Assert.True(HasError(validator.Validate(model), "PaymentDate"));
        model = Model();
        model.PaymentChannel = (PaymentChannel)999;
        Assert.True(HasError(validator.Validate(model), "PaymentChannel"));
        model = Model();
        model.Receipt = File(new string('a', DocumentInputRules.FileNameMaxLength - 3) + ".pdf", "a/b");
        Assert.True(HasError(validator.Validate(model), "Receipt"));
        model = Model();
        model.Receipt = File("a.pdf", new string('m', DocumentInputRules.MimeTypeMaxLength + 1));
        Assert.True(HasError(validator.Validate(model), "Receipt"));
    }
}
