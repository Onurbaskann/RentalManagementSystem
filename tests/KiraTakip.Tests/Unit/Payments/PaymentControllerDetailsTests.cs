using Castle.DynamicProxy;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests.Unit.Payments;

public class PaymentControllerDetailsTests
{
    private static readonly ProxyGenerator Generator = new();

    [Fact]
    public async Task Details_PutsPaymentDocumentsAndTypesIntoTypedModel()
    {
        var payment = new PaymentDetailDto { Id = 7 };
        var documents = new List<DocumentDto> { new(1, 7, 3, "Dekont", "dekont.pdf", 10, null, new DateTime(2026, 1, 1)) };
        var types = new List<DocumentTypeDto>
        {
            new(3, "Dekont", null, DocumentOwnerType.Payment, false, "pdf", 5, 1, true, true, DocumentTenantScope.Hepsi)
        };
        var paymentService = Generator.CreateInterfaceProxyWithoutTarget<IPaymentService>(
            new ReturningInterceptor(new() { ["GetByIdAsync"] = payment }));
        var documentService = Generator.CreateInterfaceProxyWithoutTarget<IDocumentService>(
            new ReturningInterceptor(new() { ["GetListAsync"] = documents, ["GetTypesAsync"] = types }));
        var controller = new PaymentController(paymentService, documentService, null!, TestBusinessClock.Create());

        var result = Assert.IsType<ViewResult>(await controller.Details(7));

        var model = Assert.IsType<PaymentDetailsViewModel>(result.Model);
        Assert.Same(payment, model.Payment);
        Assert.Same(documents, model.Documents);
        Assert.Same(types, model.DocumentTypes);
    }

    private sealed class ReturningInterceptor(Dictionary<string, object> results) : IInterceptor
    {
        public void Intercept(IInvocation invocation)
        {
            var value = results[invocation.Method.Name];
            var resultType = invocation.Method.ReturnType.GetGenericArguments()[0];
            invocation.ReturnValue = typeof(Task)
                .GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(resultType)
                .Invoke(null, [value]);
        }
    }
}
