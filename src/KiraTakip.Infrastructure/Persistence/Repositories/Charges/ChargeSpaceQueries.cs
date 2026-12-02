using System.Linq.Expressions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;

namespace KiraTakip.Repositories.Charges;

// Tahakkukun alanı: rezervasyon/sözleşmesiz elle borçta Charge.Space, sözleşmeli tahakkukta sözleşmenin
// LeaseArea satırları. Kapsam, filtre ve arama aynı koşulu buradan alır.
internal static class ChargeSpaceQueries
{
    // F3 geçici kuralı: sözleşme alanlarından EN AZ BİRİ eşleşirse tahakkuk görünür.
    // F4'te "tüm alanlar" kuralına geçiş yalnız AnySpace içindeki areas.Any(...) satırının All'a çevrilmesidir
    // (servis tarafı karşılığı: ChargeDetailDto.SpacePaths kullanan ChargeService.GetDetailsAsync).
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

    public static Expression<Func<Charge, bool>> InScope(SpaceAccessScope scope)
    {
        var roots = scope.RootPaths.ToList();
        return AnySpace(space => roots.Any(root => space.Path.StartsWith(root)));
    }

    public static Expression<Func<ChargeLineItem, bool>> LineItemInScope(SpaceAccessScope scope)
    {
        var lineItem = Expression.Parameter(typeof(ChargeLineItem), "lineItem");
        var scoped = InScope(scope);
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
