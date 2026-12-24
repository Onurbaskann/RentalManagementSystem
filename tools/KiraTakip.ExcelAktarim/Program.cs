using System.Globalization;
using System.Text;
using KiraTakip.Data;
using KiraTakip.ExcelAktarim;
using KiraTakip.ExcelAktarim.Desis;
using KiraTakip.Institutions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;

return await CommandRunner.RunAsync(args);

public static class CommandRunner
{
    private const string Usage =
        "Kullanım:\n" +
        "  dry-run --excel <yol> --out <klasör>\n" +
        "  apply --excel <yol> --out <klasör> --clear-domain --onay EVET\n" +
        "  validate --excel <yol> --out <klasör> --clear-domain --onay EVET   (apply ile aynı akış, sonunda her zaman geri alır)\n" +
        DesisCommand.Usage;

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0) return Fail(Usage);

            var command = args[0];
            var options = ParseOptions(args.Skip(1).ToArray());
            if (string.Equals(command, DesisCommand.Name, StringComparison.Ordinal))
                return await DesisAsync(options);

            if (!options.TryGetValue("--excel", out var excel) || !options.TryGetValue("--out", out var outDirectory))
                return Fail(Usage);

            var repoRoot = RepoLocator.FindRoot();
            if (repoRoot is null) return Fail("Repo kökü bulunamadı.");
            if (RepoLocator.IsInside(repoRoot, outDirectory))
                return Fail("--out klasörü repo içinde olamaz.");
            if (!File.Exists(excel)) return Fail("Excel dosyası bulunamadı.");

            return command switch
            {
                "dry-run" => await DryRunAsync(excel, outDirectory),
                "apply" => await ApplyAsync(excel, outDirectory, options, commit: true),
                "validate" => await ApplyAsync(excel, outDirectory, options, commit: false),
                _ => Fail(Usage)
            };
        }
        catch (Exception ex)
        {
            return Fail($"Hata: {ex}");
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] args) => DesisCommand.ParseArguments(args);

    private static async Task<int> DesisAsync(Dictionary<string, string> options)
    {
        var (parsed, error) = DesisCommand.Parse(options);
        if (parsed is null) return Fail(error!);

        var repoRoot = RepoLocator.FindRoot();
        if (repoRoot is null) return Fail("Repo kökü bulunamadı.");
        if (RepoLocator.IsInside(repoRoot, parsed.Out))
            return Fail("--out klasörü repo içinde olamaz.");

        var configuration = DbContextProvider.LoadConfiguration();
        await using var services = ImportServices.Build(configuration);
        await EnsureInstitutionStampAsync(services);
        return await DesisImporter.RunAsync(services, parsed);
    }

    private static async Task EnsureInstitutionStampAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await InstitutionStampGuard.EnsureAsync(
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
            services.GetRequiredService<InstitutionProfile>().Code);
    }

    private static ImportPlan LoadPlan(string excel)
        => ImportPlan.Create(XlsxReader.Read(excel, ImportConstants.SheetName));

    private static async Task<int> DryRunAsync(string excel, string outDirectory)
    {
        var plan = LoadPlan(excel);

        DbSnapshot snapshot;
        try
        {
            await using var ctx = DbContextProvider.Create();
            snapshot = await DbInspector.InspectAsync(ctx);
        }
        catch (Exception ex)
        {
            snapshot = new DbSnapshot { Error = ex.GetType().Name };
        }

        ReportWriter.Write(outDirectory, plan, snapshot);
        Console.WriteLine(ReportWriter.Summary(plan, snapshot));
        Console.WriteLine($"Raporlar: {Path.GetFullPath(outDirectory)}");
        return plan.Errors.Count == 0 ? 0 : 2;
    }

    private static async Task<int> ApplyAsync(string excel, string outDirectory, Dictionary<string, string> options, bool commit)
    {
        var command = commit ? "apply" : "validate";
        if (!options.ContainsKey("--clear-domain"))
            return Fail($"{command} için --clear-domain gerekli.");
        if (!options.TryGetValue("--onay", out var approval) || !string.Equals(approval, ImportConstants.ApproveWord, StringComparison.Ordinal))
            return Fail($"{command} için --onay {ImportConstants.ApproveWord} gerekli.");

        var configuration = DbContextProvider.LoadConfiguration();
        BranchDatabaseGuard.EnsureClearableDatabase(configuration.GetConnectionString("DefaultConnection"));

        var plan = LoadPlan(excel);
        ReportWriter.Write(outDirectory, plan, null);
        if (plan.Errors.Count > 0)
        {
            Console.WriteLine(ReportWriter.Warnings(plan, null));
            return Fail("Planda hata var; veritabanına yazılmadı.");
        }

        await using var services = ImportServices.Build(configuration);
        await EnsureInstitutionStampAsync(services);
        var outcome = await ServiceImporter.RunAsync(services, plan, commitIfClean: commit);

        var utf8 = new UTF8Encoding(true);
        var rejectionPath = Path.Combine(outDirectory, ServiceReport.RejectionFile);
        if (outcome.Rejections.Count > 0)
            File.WriteAllText(rejectionPath, ServiceReport.Rejections(outcome), utf8);
        else if (File.Exists(rejectionPath))
            File.Delete(rejectionPath);

        var result = ServiceReport.Result(commit ? "APPLY SONUCU" : "VALIDATE SONUCU", plan, outcome);
        File.WriteAllText(Path.Combine(outDirectory, commit ? "apply-sonuc.txt" : "validate-sonuc.txt"), result, utf8);
        Console.WriteLine(result);
        if (outcome.Rejections.Count > 0)
            Console.Error.WriteLine($"Servis {outcome.Rejections.Count} kaydı reddetti; ayrıntı: {rejectionPath}");

        return outcome.Rejections.Count == 0 ? 0 : 3;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
