namespace KiraTakip.Web.Authorization;

/// <summary>Filter'ın yetki kapsamı başlatmasını atlar; başka hiçbir denetimi atlamaz.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SkipPermissionScopeAttribute : Attribute
{
}
