namespace KiraTakip.Tests;

// Sözleşme formunun adım sırası iş bağımlılığını izler: tek kiracıda kiracı → süre → alan (doluluk tarihe ve kiracının
// ön tahsisine bağlı) → ödeme → tarife; paylaşımlıda süre → alan → kiracılar.
public class LeaseFormStepFlowArchitectureTests
{
    private static readonly string WebRoot = FindWebRoot();

    [Fact]
    public void SingleLeaseForm_OrdersStepsByDependency()
    {
        var form = Read("Views", "Lease", "_LeaseForm.cshtml");

        AssertOrdered(form, "_LeaseKindChoice", "id=\"step-tenant\"", "id=\"step-dates\"", "id=\"step-space\"",
            "id=\"step-payment\"", "id=\"step-rate\"", "id=\"step-notes\"");
    }

    [Fact]
    public void GroupLeaseForm_OrdersStepsByDependency()
    {
        var form = Read("Views", "Lease", "GroupForm.cshtml");

        // Paylaşımlıda kiracılar alandan sonra gelir: pay dağıtımı (m²) alanın büyüklüğüne bağlıdır.
        AssertOrdered(form, "_LeaseKindChoice", "id=\"step-dates\"", "id=\"step-space\"", "_LeaseGroupMembersCard",
            "id=\"step-payment\"", "id=\"step-notes\"");
    }

    [Fact]
    public void LockedSteps_UseInertNotDisabled()
    {
        var steps = Read("wwwroot", "js", "lease-steps.js");
        var form = Read("Views", "Lease", "_LeaseForm.cshtml");

        Assert.Contains("$el.inert = stepLocked('space')", form);
        Assert.Contains("if (this.readOnly) return false;", steps);
        Assert.DoesNotContain(":disabled=\"stepLocked", form);
    }

    // Aramada tıklanan satır close() ile silinir; ref sonradan çözülemez ve kiracı seçimi forma geçmezdi.
    [Fact]
    public void UniSelects_CaptureHiddenInputBeforeClosing()
    {
        var js = Read("wwwroot", "js", "uni-components.js");

        Assert.Equal(2, js.Split("const input = this.$refs.hiddenInput;").Length - 1);
    }

    private static void AssertOrdered(string text, params string[] markers)
    {
        var last = -1;
        foreach (var marker in markers)
        {
            var index = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(index > last, $"'{marker}' beklenen sırada değil.");
            last = index;
        }
    }

    private static string Read(params string[] segments)
        => File.ReadAllText(Path.Combine([WebRoot, .. segments]));

    private static string FindWebRoot()
    {
        foreach (var startPath in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Web");
                if (Directory.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src/KiraTakip.Web proje yolu bulunamadı.");
    }
}
