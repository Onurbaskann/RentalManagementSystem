using KiraTakip.ExcelAktarim.Desis;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public sealed class DesisImportRulesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "desis-ice-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(1, 0, 0, true)]
    [InlineData(0, 1, 0, true)]
    [InlineData(0, 0, 1, true)]
    public void EmptyDatabaseError_OnlyWhenAnyRowExists(int spaces, int tenants, int leases, bool rejected)
    {
        Assert.Equal(rejected, DesisImportRules.EmptyDatabaseError(spaces, tenants, leases) is not null);
    }

    [Fact]
    public void DocumentName_KeepsOriginalPdfName()
    {
        var name = DesisImportRules.ResolveDocumentName("Test Sozlesme.PDF", 7);

        Assert.Equal("Test Sozlesme.PDF", name.Name);
        Assert.True(name.IsPdf);
        Assert.Empty(name.Notes);
    }

    [Fact]
    public void DocumentName_WithoutExtension_AppendsPdf()
    {
        var name = DesisImportRules.ResolveDocumentName("Test Sozlesme", 7);

        Assert.Equal("Test Sozlesme.pdf", name.Name);
        Assert.True(name.IsPdf);
        Assert.Single(name.Notes);
    }

    [Fact]
    public void DocumentName_DotInsideNameWithoutRealExtension_AppendsPdf()
    {
        var name = DesisImportRules.ResolveDocumentName("Test No.12 ek", 7);

        Assert.Equal("Test No.12 ek.pdf", name.Name);
    }

    [Fact]
    public void DocumentName_TooLong_TruncatedKeepingExtension()
    {
        var name = DesisImportRules.ResolveDocumentName(new string('a', 400) + ".pdf", 7);

        Assert.Equal(DesisConstants.DocumentNameMaxLength, name.Name.Length);
        Assert.EndsWith(".pdf", name.Name);
        Assert.Single(name.Notes);
    }

    [Fact]
    public void DocumentName_TooLongWithoutExtension_StillEndsWithPdfAt255()
    {
        var name = DesisImportRules.ResolveDocumentName(new string('b', 300), 7);

        Assert.Equal(DesisConstants.DocumentNameMaxLength, name.Name.Length);
        Assert.EndsWith(".pdf", name.Name);
        Assert.Equal(2, name.Notes.Count);
    }

    [Fact]
    public void DocumentName_OtherExtension_NotPdf()
    {
        Assert.False(DesisImportRules.ResolveDocumentName("test.docx", 7).IsPdf);
    }

    [Fact]
    public void DocumentName_EmptyOrPathOnly_GeneratesName()
    {
        var name = DesisImportRules.ResolveDocumentName("klasor\\", 7);

        Assert.Equal("sozlesme-7.pdf", name.Name);
    }

    [Theory]
    [InlineData(5L * 1024 * 1024, false)]
    [InlineData(5L * 1024 * 1024 + 1, true)]
    public void DocumentLimit_FiveMegabytes(long bytes, bool exceeds)
    {
        Assert.Equal(exceeds, DesisImportRules.ExceedsDocumentLimit(bytes));
    }

    [Theory]
    [InlineData("Onaylandı", "Ödendi", DesisPaymentDisposition.Approve)]
    [InlineData("Onaylandı", "Mutabakat bekliyor", DesisPaymentDisposition.LeaveUnapproved)]
    [InlineData("Mutabakat bekliyor", "Açık", DesisPaymentDisposition.LeaveUnapproved)]
    [InlineData("onaylandı", "ödendi", DesisPaymentDisposition.Approve)]
    [InlineData("İptal", "Ödendi", DesisPaymentDisposition.Skip)]
    [InlineData("", "Ödendi", DesisPaymentDisposition.Skip)]
    public void PaymentDisposition_ByStatus(string payment, string charge, DesisPaymentDisposition expected)
    {
        Assert.Equal(expected, DesisImportRules.PaymentDisposition(payment, charge));
    }

    [Fact]
    public void PaymentDescription_NoneForPlainPayment()
    {
        Assert.Null(DesisImportRules.PaymentDescription(false, 1));
    }

    [Fact]
    public void PaymentDescription_UnapprovedUsesDecisionText()
    {
        Assert.Equal(
            "DESİS aktarımı: Bu ödeme, aktarım için verilen DESİS dosyasında 'Mutabakat bekliyor' durumunda olduğu için onaylanmadan aktarılmıştır. Mutabakat tamamlanınca onaylanmalıdır.",
            DesisImportRules.PaymentDescription(true, 1));
    }

    [Fact]
    public void PaymentDescription_SplitUsesDecisionText()
    {
        Assert.Equal(
            "DESİS aktarımı: Tek havalenin 3 borca dağıtılmış parçasıdır.",
            DesisImportRules.PaymentDescription(false, 3));
    }

    [Fact]
    public void PaymentDescription_UnapprovedAndSplit_Combined()
    {
        var text = DesisImportRules.PaymentDescription(true, 2);

        Assert.StartsWith(DesisConstants.PaymentUnapprovedNote, text);
        Assert.EndsWith("Tek havalenin 2 borca dağıtılmış parçasıdır.", text);
        Assert.True(text!.Length <= 500);
    }

    [Theory]
    [InlineData("Nakit", PaymentChannel.Cash)]
    [InlineData("Kredi Kartı", PaymentChannel.Card)]
    [InlineData("EFT", PaymentChannel.Eft)]
    [InlineData("Havale", PaymentChannel.BankTransfer)]
    [InlineData("Banka havalesi", PaymentChannel.BankTransfer)]
    [InlineData("BANKA HAVALESİ", PaymentChannel.BankTransfer)]
    [InlineData("Çek", PaymentChannel.Other)]
    [InlineData("", PaymentChannel.Other)]
    public void ChannelOf_MapsMethodNames(string method, PaymentChannel expected)
    {
        Assert.Equal(expected, DesisImportRules.ChannelOf(method));
    }

    [Fact]
    public void SplitAcrossLineItems_FillsInOrderAndReportsLeftover()
    {
        var (parts, leftover) = DesisImportRules.SplitAcrossLineItems(250m, [(1, 100m), (2, 100m), (3, 30m)]);

        Assert.Equal(new[] { new DesisAllocationPart(1, 100m), new DesisAllocationPart(2, 100m), new DesisAllocationPart(3, 30m) }, parts);
        Assert.Equal(20m, leftover);
    }

    [Fact]
    public void SplitAcrossLineItems_SkipsFullLinesAndStopsWhenCovered()
    {
        var (parts, leftover) = DesisImportRules.SplitAcrossLineItems(40m, [(1, 0m), (2, 100m), (3, 50m)]);

        Assert.Equal(new[] { new DesisAllocationPart(2, 40m) }, parts);
        Assert.Equal(0m, leftover);
    }

    [Fact]
    public void OrphanRentChanges_ReportsEmptyAndUnknownContracts()
    {
        var start = new DateTime(2024, 1, 1);
        var contracts = new[] { DesisTestData.Contract(7, start, start.AddYears(3)) };
        var changes = new[]
        {
            DesisTestData.RentChange(1, 7),
            DesisTestData.RentChange(2, 99),
            new DesisRentChangeRow(3, 3, null, [], null)
        };

        var lines = DesisImportRules.OrphanRentChanges(changes, contracts);

        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(DesisReportCategory.Excluded, l.Category));
        Assert.Contains(lines, l => l.Subject.EndsWith(" 2"));
        Assert.Contains(lines, l => l.Subject.EndsWith(" 3"));
    }

    [Fact]
    public void ResolvePackagePath_AcceptsNestedRelativePath()
    {
        var path = DesisImportRules.ResolvePackagePath(_dir, "Ekler/a/b.pdf");

        Assert.Equal(Path.Combine(Path.GetFullPath(_dir), "Ekler", "a", "b.pdf"), path);
    }

    [Theory]
    [InlineData("../Paket-eski/x.pdf")]
    [InlineData("..\\x.pdf")]
    [InlineData("Ekler/../../x.pdf")]
    [InlineData("C:\\Windows\\x.pdf")]
    [InlineData("/etc/x.pdf")]
    [InlineData("")]
    public void ResolvePackagePath_RejectsEscapes(string relative)
    {
        Assert.Null(DesisImportRules.ResolvePackagePath(_dir, relative));
    }

    [Fact]
    public void ResolvePackagePath_RejectsSiblingFolderWithSamePrefix()
    {
        var root = Path.Combine(_dir, "Paket");
        var sibling = DesisImportRules.ResolvePackagePath(root, "../Paket-eski/x.pdf");

        Assert.Null(sibling);
    }

    [Fact]
    public void UnattemptedAttachmentReason_ByKind()
    {
        DesisAttachmentRow Row(int? contract, int? payment, int? charge)
            => new(1, contract, payment, charge, "Tür", "ad.pdf", "yol/ad.pdf", 10, string.Empty, string.Empty);

        Assert.Contains("Sözleşmesiz", DesisImportRules.UnattemptedAttachmentReason(Row(null, null, null), false));
        Assert.Contains("tahakkuka", DesisImportRules.UnattemptedAttachmentReason(Row(5, 1, null), false));
        Assert.Contains("aktarılmadı", DesisImportRules.UnattemptedAttachmentReason(Row(5, null, null), true));
        Assert.Contains("planında yok", DesisImportRules.UnattemptedAttachmentReason(Row(5, null, null), false));
    }

    [Fact]
    public void MappingCsv_WriterOutput_ReadsBackAndBuildsRetryContext()
    {
        var result = new DesisRunResult();
        result.Mappings.Add(new DesisMapping(DesisMappingKind.Space, "EU/Bornova/EU.12", "101"));
        result.Mappings.Add(new DesisMapping(DesisMappingKind.Space, "HAZ", "102", "not; noktalı \"tırnaklı\""));
        result.Mappings.Add(new DesisMapping(DesisMappingKind.Tenant, "12", "201"));
        result.Mappings.Add(new DesisMapping(DesisMappingKind.Tenant, "K3", "202"));
        result.Mappings.Add(new DesisMapping(DesisMappingKind.Lease, "12", "301"));
        result.Mappings.Add(new DesisMapping(DesisMappingKind.Payment, "5/9", "401"));

        DesisReportWriter.Write(_dir, result);
        var read = DesisImportRules.ParseMappings(File.ReadAllText(Path.Combine(_dir, DesisReportWriter.MappingFile)));

        Assert.Equal(result.Mappings.ToArray(), read.ToArray());

        var context = DesisRetryContext.FromMappings(read);
        Assert.Equal(101, context.SpaceIdByKey["EU/Bornova/EU.12"]);
        Assert.Equal(102, context.SpaceIdByKey["HAZ"]);
        Assert.Equal(201, context.TenantIdByContract[12]);
        Assert.False(context.TenantIdByContract.ContainsKey(3));
        Assert.Equal(301, context.LeaseIdByContract[12]);
    }

    [Fact]
    public void ParseMappings_IgnoresUnknownKindsAndShortRows()
    {
        var csv = "Tür;DESİS ID;Sistem ID;Not\r\nBilinmeyen;1;2;\r\nYer;A\r\nYer;B;5;\r\n";

        var read = DesisImportRules.ParseMappings(csv);

        Assert.Single(read);
        Assert.Equal(new DesisMapping(DesisMappingKind.Space, "B", "5"), read[0]);
    }
}
