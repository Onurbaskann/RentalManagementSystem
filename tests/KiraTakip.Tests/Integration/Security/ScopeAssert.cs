using KiraTakip.Infrastructure.Exceptions;

namespace KiraTakip.Tests.Integration.Security;

public static class ScopeAssert
{
    public static void Exactly(IEnumerable<int> actual, params int[] expected)
        => Assert.Equal(expected.Order().ToList(), actual.Order().ToList());

    public static void Contains(IEnumerable<int> actual, params int[] expected)
    {
        var set = actual.ToHashSet();
        foreach (var id in expected)
            Assert.Contains(id, set);
    }

    public static async Task<BusinessException> RejectsAsync(Func<Task> action, ErrorType type, string? code = null)
    {
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(action);
        Assert.Equal(type, exception.ErrorType);
        if (code != null)
            Assert.Equal(code, exception.Code);
        return exception;
    }
}
