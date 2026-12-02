using KiraTakip.Data;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Spaces;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public class SpaceLockRepositoryTests(DatabaseFixture fixture)
{
    private static readonly TimeSpan BlockedProbe = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan CompletionLimit = TimeSpan.FromSeconds(8);

    private static int NewResourceId() => Random.Shared.Next(1_000_000, int.MaxValue);

    private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan limit)
        => await Task.WhenAny(task, Task.Delay(limit)) == task;

    [Fact]
    public async Task RootLock_WithoutTransaction_Throws()
    {
        await using var ctx = fixture.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new SpaceLockRepository(ctx).AcquireRootLockAsync([NewResourceId()], SpaceLockMode.Shared));
    }

    [Fact]
    public async Task TenantPreAllocationLock_WithoutTransaction_Throws()
    {
        await using var ctx = fixture.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new SpaceLockRepository(ctx).AcquireTenantPreAllocationLockAsync([NewResourceId()]));
    }

    [Fact]
    public async Task RootLock_SharedHolders_DoNotBlockEachOther()
    {
        var rootId = NewResourceId();
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        await using var firstTx = await first.Database.BeginTransactionAsync();
        await using var secondTx = await second.Database.BeginTransactionAsync();

        await new SpaceLockRepository(first).AcquireRootLockAsync([rootId], SpaceLockMode.Shared);
        var secondShared = new SpaceLockRepository(second).AcquireRootLockAsync([rootId], SpaceLockMode.Shared);

        Assert.True(await CompletesWithinAsync(secondShared, CompletionLimit));
    }

    [Fact]
    public async Task RootLock_Exclusive_WaitsForSharedHolderToFinish()
    {
        var rootId = NewResourceId();
        await using var holder = fixture.CreateContext();
        await using var waiter = fixture.CreateContext();
        await using var holderTx = await holder.Database.BeginTransactionAsync();
        await using var waiterTx = await waiter.Database.BeginTransactionAsync();

        await new SpaceLockRepository(holder).AcquireRootLockAsync([rootId], SpaceLockMode.Shared);
        var exclusive = new SpaceLockRepository(waiter).AcquireRootLockAsync([rootId]);

        Assert.False(await CompletesWithinAsync(exclusive, BlockedProbe));
        await holderTx.CommitAsync();
        Assert.True(await CompletesWithinAsync(exclusive, CompletionLimit));
    }

    [Fact]
    public async Task RootLock_SharedWaitsForExclusiveHolderToFinish()
    {
        var rootId = NewResourceId();
        await using var holder = fixture.CreateContext();
        await using var waiter = fixture.CreateContext();
        await using var holderTx = await holder.Database.BeginTransactionAsync();
        await using var waiterTx = await waiter.Database.BeginTransactionAsync();

        await new SpaceLockRepository(holder).AcquireRootLockAsync([rootId]);
        var shared = new SpaceLockRepository(waiter).AcquireRootLockAsync([rootId], SpaceLockMode.Shared);

        Assert.False(await CompletesWithinAsync(shared, BlockedProbe));
        await holderTx.CommitAsync();
        Assert.True(await CompletesWithinAsync(shared, CompletionLimit));
    }

    [Fact]
    public async Task PaymentRoutingLock_WithoutTransaction_Throws()
    {
        await using var ctx = fixture.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new SpaceLockRepository(ctx).AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared));
    }

    [Fact]
    public async Task PaymentRoutingLock_ApprovalSharedWaitsForRoutingExclusiveHolder()
    {
        await using var routing = fixture.CreateContext();
        await using var approval = fixture.CreateContext();
        await using var routingTx = await routing.Database.BeginTransactionAsync();
        await using var approvalTx = await approval.Database.BeginTransactionAsync();

        await new SpaceLockRepository(routing).AcquirePaymentRoutingLockAsync(SpaceLockMode.Exclusive);
        var shared = new SpaceLockRepository(approval).AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared);

        Assert.False(await CompletesWithinAsync(shared, BlockedProbe));
        await routingTx.CommitAsync();
        Assert.True(await CompletesWithinAsync(shared, CompletionLimit));
    }

    [Fact]
    public async Task PaymentRoutingLock_RoutingExclusiveWaitsForApprovalSharedHolder_SharedHoldersDoNotBlock()
    {
        await using var approval = fixture.CreateContext();
        await using var otherApproval = fixture.CreateContext();
        await using var routing = fixture.CreateContext();
        await using var approvalTx = await approval.Database.BeginTransactionAsync();
        await using var otherTx = await otherApproval.Database.BeginTransactionAsync();
        await using var routingTx = await routing.Database.BeginTransactionAsync();

        await new SpaceLockRepository(approval).AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared);
        var otherShared = new SpaceLockRepository(otherApproval).AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared);
        Assert.True(await CompletesWithinAsync(otherShared, CompletionLimit));

        var exclusive = new SpaceLockRepository(routing).AcquirePaymentRoutingLockAsync(SpaceLockMode.Exclusive);
        Assert.False(await CompletesWithinAsync(exclusive, BlockedProbe));
        await approvalTx.CommitAsync();
        await otherTx.CommitAsync();
        Assert.True(await CompletesWithinAsync(exclusive, CompletionLimit));
    }

    [Fact]
    public async Task TenantPreAllocationLock_SameTenantWaits_OtherTenantDoesNot()
    {
        var tenantId = NewResourceId();
        await using var holder = fixture.CreateContext();
        await using var sameTenant = fixture.CreateContext();
        await using var otherTenant = fixture.CreateContext();
        await using var holderTx = await holder.Database.BeginTransactionAsync();
        await using var sameTx = await sameTenant.Database.BeginTransactionAsync();
        await using var otherTx = await otherTenant.Database.BeginTransactionAsync();

        await new SpaceLockRepository(holder).AcquireTenantPreAllocationLockAsync([tenantId]);
        var other = new SpaceLockRepository(otherTenant).AcquireTenantPreAllocationLockAsync([tenantId + 1]);
        var same = new SpaceLockRepository(sameTenant).AcquireTenantPreAllocationLockAsync([tenantId]);

        Assert.True(await CompletesWithinAsync(other, CompletionLimit));
        Assert.False(await CompletesWithinAsync(same, BlockedProbe));
        await holderTx.CommitAsync();
        Assert.True(await CompletesWithinAsync(same, CompletionLimit));
    }

    [Fact]
    public async Task TenantPreAllocationLock_OppositeOrderAndDuplicates_DoNotDeadlock()
    {
        var first = NewResourceId();
        var second = first + 1;

        async Task AcquireAsync(int[] tenantIds)
        {
            await using var ctx = fixture.CreateContext();
            await using var tx = await ctx.Database.BeginTransactionAsync();
            await new SpaceLockRepository(ctx).AcquireTenantPreAllocationLockAsync(tenantIds);
            await Task.Delay(150);
            await tx.CommitAsync();
        }

        var both = Task.WhenAll(
            AcquireAsync([second, first, second]),
            AcquireAsync([first, second, first]));

        Assert.True(await CompletesWithinAsync(both, CompletionLimit));
        await both;
    }

    [Fact]
    public async Task RootLock_OppositeOrderAndDuplicates_DoNotDeadlock()
    {
        var first = NewResourceId();
        var second = first + 1;

        async Task AcquireAsync(int[] rootIds)
        {
            await using var ctx = fixture.CreateContext();
            await using var tx = await ctx.Database.BeginTransactionAsync();
            await new SpaceLockRepository(ctx).AcquireRootLockAsync(rootIds);
            await Task.Delay(150);
            await tx.CommitAsync();
        }

        var both = Task.WhenAll(
            AcquireAsync([second, first, second]),
            AcquireAsync([first, second, first]));

        Assert.True(await CompletesWithinAsync(both, CompletionLimit));
        await both;
    }
}
