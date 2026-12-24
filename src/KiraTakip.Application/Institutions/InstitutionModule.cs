using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Institutions;

public static class InstitutionModule
{
    private const string CodeKey = "Institution:Code";

    public static IServiceCollection AddInstitutionModule(this IServiceCollection services, IConfiguration configuration)
    {
        var code = configuration[CodeKey];
        var category = code switch
        {
            InstitutionCodes.EgeTeknopark => InstitutionCategory.Private,
            InstitutionCodes.EgeUniversitesi => InstitutionCategory.Public,
            _ => throw new InvalidOperationException(
                $"'{CodeKey}' geçersiz: '{code}'. Geçerli kodlar: {InstitutionCodes.EgeTeknopark}, {InstitutionCodes.EgeUniversitesi}.")
        };

        services.AddSingleton(new InstitutionProfile(code, category));
        return services;
    }
}
