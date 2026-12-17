using System.Reflection;
using KiraTakip.Models.Common;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Tests.Architecture;

public class ServiceInputArchitectureTests
{
    private const string ServiceNamespace = "KiraTakip.Services.Interfaces.";
    private const string DtoNamespace = "KiraTakip.Models.Dtos";

    private static readonly HashSet<string> TechnicalContracts = new(StringComparer.Ordinal)
    {
        "Banking.IBankaHareketiParser",
        "Documents.IDocumentAccessPolicy",
        "Documents.IRazorViewToStringRenderer",
        "Identity.IApplicationUserManager",
        "Identity.ICurrentUserContext",
        "Identity.ICurrentUserPermissions",
        "Identity.IPermissionScopeCache",
        "Identity.IPermissionScopeCacheInvalidator",
        "Identity.IPermissionScopeInitializer",
        "Identity.IPermissionScopeReader",
        "Identity.ISecureTokenService",
        "Identity.IUserPermissionCache",
        "Identity.IUserPermissionCacheInvalidator",
        "Identity.IUserSecurityService",
        "Leases.ILeaseApplicationRules",
        "Leases.ILeaseApproverPolicy",
        "Notifications.IMailService",
        "Notifications.ISmtpConfigurationValidator",
        "Payments.IOnlinePaymentBusinessRules",
        "Payments.IOnlinePaymentProvider",
        "Payments.IOperationalPolicyProvider",
        "Payments.IPaymentBusinessRules",
        "Payments.IPaymentStoreRoutingBusinessRules",
        "Payments.IStoreAccountCredentialProtector",
        "Payments.IStoreBusinessRules",
        "Reservations.IReservationBusinessRules",
        "Reservations.IReservationPolicyProvider",
        "Security.IMaskingService",
        "Settings.IBusinessClock"
    };

    [Fact]
    public void ApplicationServiceInputs_MatchTheLegacySignatureList()
    {
        var application = typeof(ISpaceService).Assembly;
        var violations = application.GetTypes()
            .Where(type => type.IsInterface && type.FullName!.StartsWith(ServiceNamespace, StringComparison.Ordinal)
                && !TechnicalContracts.Contains(type.FullName[ServiceNamespace.Length..]))
            .SelectMany(type => type.GetMethods())
            .Where(method => !method.IsSpecialName && !HasValidInput(method, application))
            .Select(Signature)
            .ToHashSet(StringComparer.Ordinal);

        using var reader = new StreamReader(typeof(ServiceInputArchitectureTests).Assembly
            .GetManifestResourceStream("LegacyServiceInputSignatures.txt")!);
        var legacy = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } signature)
            Assert.True(legacy.Add(signature), $"Duplicate legacy signature: {signature}");

        var newViolations = violations.Except(legacy).Order(StringComparer.Ordinal);
        var staleEntries = legacy.Except(violations).Order(StringComparer.Ordinal);
        Assert.True(legacy.SetEquals(violations),
            $"New violations:\n{string.Join('\n', newViolations)}\nStale entries:\n{string.Join('\n', staleEntries)}");
    }

    private static bool HasValidInput(MethodInfo method, Assembly application)
    {
        var parameters = method.GetParameters();
        if (parameters.Length > 0 && parameters[^1].ParameterType == typeof(CancellationToken))
            parameters = parameters[..^1];

        return parameters.Length == 0 ||
            (parameters.Length == 1 && IsInputDto(parameters[0].ParameterType, application));
    }

    private static bool IsInputDto(Type type, Assembly application)
        => type == typeof(TableQuery) ||
            (type.Assembly == application && type.IsClass && !type.IsAbstract &&
             (type.Namespace == DtoNamespace || type.Namespace?.StartsWith(DtoNamespace + ".", StringComparison.Ordinal) == true) &&
             (type.Name.EndsWith("Input", StringComparison.Ordinal) || type.Name.EndsWith("Query", StringComparison.Ordinal) ||
              type.Name.EndsWith("Command", StringComparison.Ordinal)));

    private static string Signature(MethodInfo method)
        => $"{method.DeclaringType!.FullName}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => TypeName(p.ParameterType)))})";

    private static string TypeName(Type type)
        => type.IsGenericType
            ? $"{type.GetGenericTypeDefinition().FullName}<{string.Join(", ", type.GenericTypeArguments.Select(TypeName))}>"
            : type.FullName ?? type.Name;
}
