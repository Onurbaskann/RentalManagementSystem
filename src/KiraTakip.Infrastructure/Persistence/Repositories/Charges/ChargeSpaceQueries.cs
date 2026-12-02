using System.Linq.Expressions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Repositories.Leases;

namespace KiraTakip.Repositories.Charges;

// Tahakkukun alanı: rezervasyon/sözleşmesiz elle borçta Charge.Space, sözleşmeli tahakkukta sözleşmenin
// LeaseArea satırları. Kapsam, filtre ve arama aynı koşulu buradan alır.
internal static class ChargeSpaceQueries
{
    // Filtre/arama ifadesi: sözleşme alanlarından EN AZ BİRİ eşleşirse tahakkuk eşleşir (kapsam değil; kapsam InScope).
    public static Expression<Func<Charge, bool>> AnySpace(Expression<Func<Space, bool>> match)
    {
        var charge = Expression.Parameter(typeof(Charge), "charge");
        var area = Expression.Parameter(typeof(LeaseArea), "area");
        var chargeSpace = Expression.Property(charge, nameof(Charge.Space));

        var direct = Expression.AndAlso(
            Expression.NotEqual(chargeSpace, Expression.Constant(null, typeof(Space))),
            Inline(match, chargeSpace));

        var areaMatch = Expression.Lambda<Func<LeaseArea, bool>>(
            Inline(match, Expression.Property(area, nameof(LeaseArea.Space))),
            area);
        var areas = Expression.Property(
            Expression.Property(charge, nameof(Charge.Lease)),
            nameof(Lease.Areas));
        var anyArea = Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Any),
            [typeof(LeaseArea)],
            areas,
            areaMatch);
        var viaLease = Expression.AndAlso(
            Expression.NotEqual(
                Expression.Property(charge, nameof(Charge.LeaseId)),
                Expression.Constant(null, typeof(int?))),
            anyArea);

        return Expression.Lambda<Func<Charge, bool>>(Expression.OrElse(direct, viaLease), charge);
    }

    // K32/K47: sözleşmeli tahakkuk yalnız sözleşmenin TÜM alanları kapsamdaysa, sözleşmesiz tahakkuk Charge.Space kapsamdaysa görünür.
    public static Expression<Func<Charge, bool>> InScope(SpaceAccessScope scope)
    {
        var roots = scope.RootPaths.ToList();
        var charge = Expression.Parameter(typeof(Charge), "charge");
        var leaseAll = LeaseScopeQueries.AllAreasInScope(scope);
        var viaLease = new ParameterReplacer(leaseAll.Parameters[0], Expression.Property(charge, nameof(Charge.Lease)))
            .Visit(leaseAll.Body);
        Expression<Func<Charge, bool>> direct = item => item.Space != null
            && roots.Any(root => item.Space.Path.StartsWith(root));
        var viaSpace = new ParameterReplacer(direct.Parameters[0], charge).Visit(direct.Body);

        return Expression.Lambda<Func<Charge, bool>>(
            Expression.Condition(
                Expression.NotEqual(
                    Expression.Property(charge, nameof(Charge.LeaseId)),
                    Expression.Constant(null, typeof(int?))),
                viaLease,
                viaSpace),
            charge);
    }

    public static Expression<Func<ChargeLineItem, bool>> LineItemInScope(SpaceAccessScope scope)
        => ForLineItem(InScope(scope));

    // Gelir raporu (K33) ön süzgeci: kalemin kapsamdaki (ve varsa alan filtresi alt ağacındaki) en az bir alan payı var.
    // Pay hesabı bellekte yapılır; bu yalnız yüklenecek kalemleri daraltır. Global + filtresiz çağrıda süzmez
    // (alansız/detaysız kalem de global toplamda kalır). filterPrefix: seçilen alanın yolu ("/1/2/").
    public static IQueryable<ChargeLineItem> ApplyRevenueShareScope(
        IQueryable<ChargeLineItem> query,
        SpaceAccessScope scope,
        string? filterPrefix)
    {
        if (scope.HasGlobalAccess && filterPrefix == null)
            return query;

        List<string> roots = scope.HasGlobalAccess ? new List<string> { "/" } : scope.RootPaths.ToList();
        var prefix = filterPrefix ?? "/";
        return query.Where(lineItem => lineItem.Charge.LeaseId != null
            ? lineItem.Details.Any(detail =>
                roots.Any(root => detail.LeaseArea.Space.Path.StartsWith(root))
                && detail.LeaseArea.Space.Path.StartsWith(prefix))
            : lineItem.Charge.Space != null
                && roots.Any(root => lineItem.Charge.Space.Path.StartsWith(root))
                && lineItem.Charge.Space.Path.StartsWith(prefix));
    }

    public static Expression<Func<PaymentAllocation, bool>> PaymentInScope(SpaceAccessScope scope)
    {
        var payment = Expression.Parameter(typeof(PaymentAllocation), "payment");
        var scoped = InScope(scope);
        var body = new ParameterReplacer(
            scoped.Parameters[0],
            Expression.Property(payment, nameof(PaymentAllocation.Charge))).Visit(scoped.Body);
        return Expression.Lambda<Func<PaymentAllocation, bool>>(body, payment);
    }

    private static Expression<Func<ChargeLineItem, bool>> ForLineItem(Expression<Func<Charge, bool>> scoped)
    {
        var lineItem = Expression.Parameter(typeof(ChargeLineItem), "lineItem");
        var body = new ParameterReplacer(
            scoped.Parameters[0],
            Expression.Property(lineItem, nameof(ChargeLineItem.Charge))).Visit(scoped.Body);
        return Expression.Lambda<Func<ChargeLineItem, bool>>(body, lineItem);
    }

    public static Expression<Func<Charge, bool>> Or(
        Expression<Func<Charge, bool>> left,
        Expression<Func<Charge, bool>> right)
    {
        var rightBody = new ParameterReplacer(right.Parameters[0], left.Parameters[0]).Visit(right.Body);
        return Expression.Lambda<Func<Charge, bool>>(Expression.OrElse(left.Body, rightBody), left.Parameters);
    }

    private static Expression Inline(Expression<Func<Space, bool>> match, Expression argument)
        => new ParameterReplacer(match.Parameters[0], argument).Visit(match.Body);

    private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == parameter ? replacement : base.VisitParameter(node);
    }
}
