using KiraTakip.ExcelAktarim.Desis;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public sealed class DesisReportWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "desis-rapor-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static readonly string[] AllFiles =
    [
        DesisReportWriter.MappingFile, DesisReportWriter.DifferencesFile, DesisReportWriter.RejectedFile,
        DesisReportWriter.ExcludedFile, DesisReportWriter.UnloadedDocumentsFile, DesisReportWriter.TruncatedFile, DesisReportWriter.PlaceholderTenantsFile,
        DesisReportWriter.DistrictAssumptionFile, DesisReportWriter.UnknownAreaFile, DesisReportWriter.EndedFile,
        DesisReportWriter.UnapprovedPaymentsFile, DesisReportWriter.OtherFile
    ];

    [Fact]
    public void Write_EmptyResult_CreatesAllFilesWithBomAndHeader()
    {
        var paths = DesisReportWriter.Write(_dir, new DesisRunResult());

        Assert.Equal(AllFiles.Length, paths.Count);
        foreach (var name in AllFiles)
        {
            var bytes = File.ReadAllBytes(Path.Combine(_dir, name));
            Assert.True(bytes.Length > 3);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            var text = File.ReadAllText(Path.Combine(_dir, name));
            Assert.Single(text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains(';', text);
        }
    }

    [Fact]
    public void Write_EscapesSeparatorAndQuotes()
    {
        var result = new DesisRunResult();
        result.Mappings.Add(new(DesisMappingKind.Tenant, "12", "34", "a;b \"c\""));

        DesisReportWriter.Write(_dir, result);

        var lines = File.ReadAllText(Path.Combine(_dir, DesisReportWriter.MappingFile))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Kiracı;12;34;\"a;b \"\"c\"\"\"", lines[1]);
    }

    [Fact]
    public void Write_DistributesPlannerLinesByCategoryAndMessage()
    {
        var result = new DesisRunResult();
        result.PlannerReport.AddRange(
        [
            new(DesisReportCategory.Excluded, "Sözleşme 101", "aktarılmaz"),
            new(DesisReportCategory.Rejected, "Taşınmaz 5", "reddedildi"),
            new(DesisReportCategory.Placeholder, "Kiracı 7", "Telefon yok", DesisReportTopic.PlaceholderTenant),
            new(DesisReportCategory.Truncated, "Kiracı 8", "Ad kısaltıldı", DesisReportTopic.Truncated),
            new(DesisReportCategory.Assumption, "Yer 1", "Adında ilçe yok; Bornova varsayıldı.", DesisReportTopic.DistrictAssumed),
            new(DesisReportCategory.Assumption, "Yer 2", "Alan 0 m²", DesisReportTopic.AreaUnknown),
            new(DesisReportCategory.Info, "Yer 3", "bilgi"),
            new(DesisReportCategory.Difference, "Sözleşme 9", "fark")
        ]);
        result.Differences.Add(new(DesisReportCategory.Difference, "Sözleşme 10", "kıst farkı"));
        result.RejectedLeases.Add(new(42, "G9 farkı"));

        DesisReportWriter.Write(_dir, result);

        string Read(string name) => File.ReadAllText(Path.Combine(_dir, name));
        Assert.Contains("Sözleşme 101", Read(DesisReportWriter.ExcludedFile));
        Assert.Contains("Taşınmaz 5", Read(DesisReportWriter.RejectedFile));
        Assert.Contains("42;G9 farkı", Read(DesisReportWriter.RejectedFile));
        Assert.Contains("Kiracı 7", Read(DesisReportWriter.PlaceholderTenantsFile));
        Assert.DoesNotContain("Kiracı 8", Read(DesisReportWriter.PlaceholderTenantsFile));
        Assert.Contains("Kiracı 8", Read(DesisReportWriter.TruncatedFile));
        Assert.Contains("Yer 1", Read(DesisReportWriter.DistrictAssumptionFile));
        Assert.Contains("Yer 2", Read(DesisReportWriter.UnknownAreaFile));
        Assert.Contains("Yer 3", Read(DesisReportWriter.OtherFile));
        Assert.Contains("Sözleşme 9", Read(DesisReportWriter.DifferencesFile));
        Assert.Contains("Sözleşme 10", Read(DesisReportWriter.DifferencesFile));
    }

    [Fact]
    public void Write_PrefixesFormulaCells_ButNotNumbers()
    {
        var result = new DesisRunResult();
        result.Mappings.Add(new(DesisMappingKind.Tenant, "=1+1", "-12.5", "@x"));
        result.UnapprovedPayments.Add(new(1, "+cmd", -50m, "-ab"));

        DesisReportWriter.Write(_dir, result);

        var map = File.ReadAllText(Path.Combine(_dir, DesisReportWriter.MappingFile)).Split("\r\n")[1];
        Assert.Equal("Kiracı;'=1+1;-12.5;'@x", map);
        var pay = File.ReadAllText(Path.Combine(_dir, DesisReportWriter.UnapprovedPaymentsFile)).Split("\r\n")[1];
        Assert.Equal("1;'+cmd;-50.00;'-ab", pay);
    }

    [Fact]
    public void Write_WritesDocumentsEndedAndUnapprovedPayments()
    {
        var result = new DesisRunResult();
        result.UnloadedDocuments.Add(new(3, "a.pdf", "5 MB üstü"));
        result.EndedLeases.Add(new(4, "Süresi doldu"));
        result.UnapprovedPayments.Add(new(5, "R1", 1234.5m, "Mutabakat bekliyor"));

        DesisReportWriter.Write(_dir, result);

        Assert.Contains("3;a.pdf;5 MB üstü", File.ReadAllText(Path.Combine(_dir, DesisReportWriter.UnloadedDocumentsFile)));
        Assert.Contains("4;Süresi doldu", File.ReadAllText(Path.Combine(_dir, DesisReportWriter.EndedFile)));
        Assert.Contains("5;R1;1234.50;Mutabakat bekliyor", File.ReadAllText(Path.Combine(_dir, DesisReportWriter.UnapprovedPaymentsFile)));
    }

    [Fact]
    public void Summary_CountsResults()
    {
        var result = new DesisRunResult();
        result.Mappings.Add(new(DesisMappingKind.Lease, "1", "2"));
        result.Mappings.Add(new(DesisMappingKind.Lease, "3", "4"));
        result.RejectedLeases.Add(new(9, "x"));
        result.UnapprovedPayments.Add(new(1, "p", 1m, "g"));
        result.PlannerReport.Add(new(DesisReportCategory.Difference, "s", "m"));
        result.Differences.Add(new(DesisReportCategory.Difference, "s", "m"));

        var summary = DesisReportWriter.Summary(result);

        Assert.Contains("Eşlenen sözleşme: 2", summary);
        Assert.Contains("Reddedilen sözleşme: 1", summary);
        Assert.Contains("Onaysız bırakılan ödeme: 1", summary);
        Assert.Contains("Fark satırı: 2", summary);
    }
}
