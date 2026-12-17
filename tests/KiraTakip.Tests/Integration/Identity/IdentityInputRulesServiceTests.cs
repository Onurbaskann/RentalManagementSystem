using KiraTakip.Data;
using KiraTakip.Domain.Identity;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Dtos.AdminUser;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Dtos.Role;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Entities;
using KiraTakip.Repositories.Identity;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class IdentityInputRulesServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public IdentityInputRulesServiceTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    private static string LongEmail(int length) => "x@test.local".PadLeft(length, 'a');

    private InvitationService InvitationService()
        => new(
            new InvitationRepository(_context), null!, null!, null!, null!, null!, null!, null!, null!, null!,
            null!, null!, null!, null!, TestBusinessClock.Create(), new DummyCurrentUserContext());

    private static AdminUserService AdminUserService()
        => new(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!,
            new KiraTakip.Tests.Integration.SecurityAccess.AccessUserContext("u1"));

    private static TenantUserService TenantUserService()
        => new(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!,
            null!, null!, new KiraTakip.Tests.Integration.SecurityAccess.AccessUserContext("u1"), new TestCurrentUserPermissions(),
            null!, null!, null!, TestBusinessClock.Create());

    private RoleService RoleService()
        => new(
            new RoleRepository(_context),
            new RolePermissionRepository(_context),
            new UserRoleRepository(_context),
            new NoOpAuditService(),
            new NoOpUserSecurityService(),
            null!,
            new NoOpUserPermissionCacheInvalidator(),
            new UnitOfWork(_context), TestBusinessClock.Create(),
            new KiraTakip.Tests.Integration.SecurityAccess.AccessUserContext("u1", 1));

    public static TheoryData<string, string?, string, string> SendViolations => new()
    {
        { "", null, "Invitation.EmailRequired", "Email" },
        { "   ", null, "Invitation.EmailRequired", "Email" },
        { "gecersiz", null, "Invitation.EmailInvalid", "Email" },
        { LongEmail(InvitationInputRules.EmailMaxLength + 1), null, "Invitation.EmailTooLong", "Email" },
        { "ok@test.local", new string('a', InvitationInputRules.FullNameMaxLength + 1), "Invitation.FullNameTooLong", "FullName" },
    };

    private static async Task AssertRejectsAsync(Func<Task> action, string code, string field)
    {
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(action);
        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
    }

    private static async Task AssertPassesFieldChecksAsync(Func<Task> action)
    {
        var exception = await Record.ExceptionAsync(action);
        Assert.IsNotType<BusinessValidationException>(exception);
    }

    [Theory]
    [MemberData(nameof(SendViolations))]
    public async Task InvitationSend_Violation_RejectedWithoutWrite(string email, string? fullName, string code, string field)
    {
        var before = await _context.Davetiyeler.IgnoreQueryFilters().CountAsync();

        await AssertRejectsAsync(
            () => InvitationService().SendAsync(new SendInvitationInput(email, fullName, 1, "u1")), code, field);

        _context.ChangeTracker.Clear();
        Assert.Equal(before, await _context.Davetiyeler.IgnoreQueryFilters().CountAsync());
    }

    [Theory]
    [MemberData(nameof(SendViolations))]
    public async Task AdminUserInvite_Violation_Rejected(string email, string? fullName, string code, string field)
        => await AssertRejectsAsync(
            () => AdminUserService().SendInvitationAsync(new SendAdminUserInvitationInput(email, fullName, 1, true, [])),
            code, field);

    [Theory]
    [MemberData(nameof(SendViolations))]
    public async Task TenantInvite_Violation_Rejected(string email, string? fullName, string code, string field)
        => await AssertRejectsAsync(
            () => TenantUserService().SendInvitationAsync(new SendTenantInvitationInput(1, email, fullName, 1, null)),
            code, field);

    [Fact]
    public async Task InvitationSend_LimitValues_PassFieldChecks()
    {
        var input = new SendInvitationInput(
            LongEmail(InvitationInputRules.EmailMaxLength), new string('a', InvitationInputRules.FullNameMaxLength), 1, "u1");

        await AssertPassesFieldChecksAsync(() => InvitationService().SendAsync(input));
        await AssertPassesFieldChecksAsync(() => AdminUserService().SendInvitationAsync(
            new SendAdminUserInvitationInput(input.Email, input.FullName, 1, true, [])));
        await AssertPassesFieldChecksAsync(() => TenantUserService().SendInvitationAsync(
            new SendTenantInvitationInput(1, input.Email, input.FullName, 1, null)));
    }

    [Theory]
    [InlineData("", "Invitation.FullNameRequired")]
    [InlineData("   ", "Invitation.FullNameRequired")]
    public async Task InviteAccept_BlankFullName_Rejected(string fullName, string code)
        => await AssertRejectsAsync(
            () => InvitationService().AcceptAsync(new AcceptInput("token", fullName, "Abc123!x", "Abc123!x")),
            code, "FullName");

    [Fact]
    public async Task InviteAccept_FullNameAboveLimit_Rejected()
        => await AssertRejectsAsync(
            () => InvitationService().AcceptAsync(
                new AcceptInput("token", new string('a', InvitationInputRules.FullNameMaxLength + 1), "Abc123!x", "Abc123!x")),
            "Invitation.FullNameTooLong", "FullName");

    [Fact]
    public async Task InviteAccept_FullNameAtLimit_PassesFieldChecks()
        => await AssertPassesFieldChecksAsync(() => InvitationService().AcceptAsync(
            new AcceptInput("token", new string('a', InvitationInputRules.FullNameMaxLength), "Abc123!x", "Abc123!x")));

    [Theory]
    [InlineData("")]
    [InlineData("Abc123!y")]
    [InlineData("abc123!x")]
    public async Task InviteAccept_PasswordConfirmMissingOrDifferent_Rejected(string passwordConfirm)
    {
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => InvitationService().AcceptAsync(new AcceptInput("token", "Ad Soyad", "Abc123!x", passwordConfirm)));
        Assert.Equal("Invitation.PasswordConfirmMismatch", exception.Code);
        Assert.Equal("PasswordConfirm", exception.Field);
        Assert.Equal("Şifreler eşleşmiyor.", exception.Message);
    }

    public static TheoryData<string?, string?, string, string> RoleViolations => new()
    {
        { "", null, "Role.NameRequired", "Name" },
        { "  ", null, "Role.NameRequired", "Name" },
        { new string('a', RoleInputRules.NameMaxLength + 1), null, "Role.NameTooLong", "Name" },
        { "Rol", new string('a', RoleInputRules.DescriptionMaxLength + 1), "Role.DescriptionTooLong", "Description" },
    };

    [Theory]
    [MemberData(nameof(RoleViolations))]
    public async Task RoleCreate_Violation_RejectedWithoutWrite(string name, string? description, string code, string field)
    {
        var before = await _context.Roller.IgnoreQueryFilters().CountAsync();

        await AssertRejectsAsync(
            () => RoleService().CreateRoleAsync(new CreateRoleInput(name, description, "u1")), code, field);

        _context.ChangeTracker.Clear();
        Assert.Equal(before, await _context.Roller.IgnoreQueryFilters().CountAsync());
    }

    [Theory]
    [MemberData(nameof(RoleViolations))]
    public async Task RoleUpdate_Violation_Rejected(string name, string? description, string code, string field)
        => await AssertRejectsAsync(
            () => RoleService().UpdateRoleAsync(new UpdateRoleInput(1, name, description, "u1")), code, field);

    [Theory]
    [MemberData(nameof(RoleViolations))]
    public async Task TenantRoleCreate_Violation_RejectedWithoutWrite(string name, string? description, string code, string field)
    {
        var before = await _context.Roller.IgnoreQueryFilters().CountAsync();

        await AssertRejectsAsync(
            () => RoleService().CreateTenantRoleAsync(new CreateTenantRoleInput(name, description, [])), code, field);

        _context.ChangeTracker.Clear();
        Assert.Equal(before, await _context.Roller.IgnoreQueryFilters().CountAsync());
    }

    [Theory]
    [MemberData(nameof(RoleViolations))]
    public async Task TenantRoleUpdate_Violation_Rejected(string name, string? description, string code, string field)
        => await AssertRejectsAsync(
            () => RoleService().UpdateTenantRoleAsync(new UpdateTenantRoleInput(1, name, description, [])), code, field);

    [Fact]
    public async Task RoleCreate_LimitValues_Accepted()
    {
        var name = ("R" + Guid.NewGuid().ToString("N")).PadRight(RoleInputRules.NameMaxLength, 'a');

        var role = await RoleService().CreateRoleAsync(
            new CreateRoleInput(name, new string('d', RoleInputRules.DescriptionMaxLength), "u1"));

        Assert.Equal(RoleInputRules.NameMaxLength, role.Name.Length);
        Assert.True(await _context.Roller.AnyAsync(r => r.Id == role.Id));
    }
}
