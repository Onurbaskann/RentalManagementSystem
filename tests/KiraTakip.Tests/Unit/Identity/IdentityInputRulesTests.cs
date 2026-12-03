using KiraTakip.Domain.Identity;
using KiraTakip.Models.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class PasswordPolicyIdentityParityTests
{
    private static UserManager<ApplicationUser> Manager()
    {
        var options = new IdentityOptions();
        options.Password.RequiredLength = PasswordInputRules.RequiredLength;
        options.Password.RequireDigit = PasswordInputRules.RequireDigit;
        options.Password.RequireUppercase = PasswordInputRules.RequireUppercase;
        options.Password.RequireLowercase = PasswordInputRules.RequireLowercase;
        options.Password.RequireNonAlphanumeric = PasswordInputRules.RequireNonAlphanumeric;
        return new UserManager<ApplicationUser>(
            new Castle.DynamicProxy.ProxyGenerator().CreateInterfaceProxyWithoutTarget<IUserStore<ApplicationUser>>(),
            Options.Create(options), new PasswordHasher<ApplicationUser>(),
            [], [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), null!,
            NullLogger<UserManager<ApplicationUser>>.Instance);
    }

    [Theory]
    [InlineData("Abc12!")]
    [InlineData("Abcdeş1")]
    [InlineData("ŞİFRE1!x")]
    [InlineData("ŞİFRE1!")]
    [InlineData("şifre1!A")]
    [InlineData("ŞİFRE1x")]
    [InlineData("Abcdefg1")]
    [InlineData("abcdef1!")]
    [InlineData("Ab1!")]
    [InlineData("١٢٣Abc!")]
    [InlineData("abcdef")]
    public async Task Rules_AgreeWithRealIdentityPasswordValidator(string password)
    {
        var result = await new PasswordValidator<ApplicationUser>()
            .ValidateAsync(Manager(), new ApplicationUser(), password);

        Assert.Equal(result.Succeeded, PasswordInputRules.Violations(password).Count == 0);
    }

    [Fact]
    public void TurkishLetter_CountsAsSpecialCharacter()
        => Assert.Empty(PasswordInputRules.Violations("Abcdeş1"));
}

public class IdentityInputRulesTests
{
    [Fact]
    public void InvitationRules_AcceptLimitAndRejectOneOver()
    {
        Assert.True(InvitationInputRules.IsEmailWithinLimit(new string('a', InvitationInputRules.EmailMaxLength)));
        Assert.False(InvitationInputRules.IsEmailWithinLimit(new string('a', InvitationInputRules.EmailMaxLength + 1)));
        Assert.True(InvitationInputRules.IsFullNameWithinLimit(new string('a', InvitationInputRules.FullNameMaxLength)));
        Assert.False(InvitationInputRules.IsFullNameWithinLimit(new string('a', InvitationInputRules.FullNameMaxLength + 1)));
        Assert.True(InvitationInputRules.IsFullNameWithinLimit(null));
    }

    [Fact]
    public void RoleRules_AcceptLimitAndRejectOneOver()
    {
        Assert.True(RoleInputRules.IsNameWithinLimit(new string('a', RoleInputRules.NameMaxLength)));
        Assert.False(RoleInputRules.IsNameWithinLimit(new string('a', RoleInputRules.NameMaxLength + 1)));
        Assert.True(RoleInputRules.IsDescriptionWithinLimit(new string('a', RoleInputRules.DescriptionMaxLength)));
        Assert.False(RoleInputRules.IsDescriptionWithinLimit(new string('a', RoleInputRules.DescriptionMaxLength + 1)));
        Assert.True(RoleInputRules.IsDescriptionWithinLimit(null));
    }

    [Theory]
    [InlineData("Abc12!", 0)]
    [InlineData("Ab1!", 1)]
    [InlineData("abcdef1!", 1)]
    [InlineData("ABCDEF1!", 1)]
    [InlineData("Abcdefg!", 1)]
    [InlineData("Abcdefg1", 1)]
    [InlineData("abcdef", 3)]
    public void Password_ViolationsMatchPolicy(string password, int expectedViolations)
        => Assert.Equal(expectedViolations, PasswordInputRules.Violations(password).Count);

    [Fact]
    public void Password_HelpTextMentionsEveryRule()
    {
        var help = PasswordInputRules.HelpText();
        Assert.Contains(PasswordInputRules.RequiredLength.ToString(), help);
        Assert.Contains("büyük harf", help);
        Assert.Contains("küçük harf", help);
        Assert.Contains("rakam", help);
        Assert.Contains("özel karakter", help);
    }
}

public class IdentityValidatorParityTests
{
    private static bool Rejects(IReadOnlyCollection<KiraTakip.Infrastructure.Validation.ValidationError> errors, string field)
        => errors.Any(error => error.Field == field);

    [Theory]
    [InlineData("Abc12!", false)]
    [InlineData("abcdef1!", true)]
    [InlineData("ABCDEF1!", true)]
    [InlineData("Abcdefg!", true)]
    [InlineData("Abcdefg1", true)]
    [InlineData("Ab1!", true)]
    public void PasswordForms_RejectSameAsPolicy(string password, bool rejected)
    {
        var accept = new InviteAcceptViewModelValidator().Validate(
            new InviteAcceptViewModel { FullName = "Ad", Password = password, PasswordConfirm = password });
        var reset = new ResetPasswordViewModelValidator().Validate(
            new ResetPasswordViewModel { Password = password, PasswordConfirm = password });
        var change = new ChangePasswordViewModelValidator().Validate(
            new ChangePasswordViewModel { CurrentPassword = "x", NewPassword = password, NewPasswordConfirm = password });

        Assert.Equal(rejected, Rejects(accept.Errors, "Password"));
        Assert.Equal(rejected, Rejects(reset.Errors, "Password"));
        Assert.Equal(rejected, Rejects(change.Errors, "NewPassword"));
        Assert.Equal(rejected, PasswordInputRules.Violations(password).Count > 0);
    }

    [Fact]
    public void InviteAccept_FullNameRequiredAndLimited()
    {
        Assert.True(Rejects(new InviteAcceptViewModelValidator().Validate(
            new InviteAcceptViewModel { FullName = " ", Password = "Abc12!", PasswordConfirm = "Abc12!" }).Errors, "FullName"));
        Assert.True(Rejects(new InviteAcceptViewModelValidator().Validate(
            new InviteAcceptViewModel { FullName = new string('a', InvitationInputRules.FullNameMaxLength + 1), Password = "Abc12!", PasswordConfirm = "Abc12!" }).Errors, "FullName"));
        Assert.False(Rejects(new InviteAcceptViewModelValidator().Validate(
            new InviteAcceptViewModel { FullName = new string('a', InvitationInputRules.FullNameMaxLength), Password = "Abc12!", PasswordConfirm = "Abc12!" }).Errors, "FullName"));
    }

    [Fact]
    public void InviteForms_RejectSameBoundariesAsRules()
    {
        var tooLongEmail = "x@test.local".PadLeft(InvitationInputRules.EmailMaxLength + 1, 'a');
        var limitEmail = "x@test.local".PadLeft(InvitationInputRules.EmailMaxLength, 'a');
        var tooLongName = new string('a', InvitationInputRules.FullNameMaxLength + 1);

        var admin = new AdminUserInviteViewModelValidator();
        Assert.True(Rejects(admin.Validate(new AdminUserInviteViewModel { Email = tooLongEmail, RoleId = 1 }).Errors, "Email"));
        Assert.False(Rejects(admin.Validate(new AdminUserInviteViewModel { Email = limitEmail, RoleId = 1 }).Errors, "Email"));
        Assert.True(Rejects(admin.Validate(new AdminUserInviteViewModel { Email = "a@b.co", FullName = tooLongName, RoleId = 1 }).Errors, "FullName"));

        var tenant = new TenantInvitationFormViewModelValidator();
        Assert.True(Rejects(tenant.Validate(new TenantInvitationFormViewModel { Email = tooLongEmail, RoleId = 1 }).Errors, "Email"));
        Assert.False(Rejects(tenant.Validate(new TenantInvitationFormViewModel { Email = limitEmail, RoleId = 1 }).Errors, "Email"));
        Assert.True(Rejects(tenant.Validate(new TenantInvitationFormViewModel { Email = "a@b.co", FullName = tooLongName, RoleId = 1 }).Errors, "FullName"));
    }

    [Fact]
    public void RoleForms_RejectSameBoundariesAsRules()
    {
        var tooLongName = new string('a', RoleInputRules.NameMaxLength + 1);
        var tooLongDescription = new string('a', RoleInputRules.DescriptionMaxLength + 1);

        Assert.True(Rejects(new RoleCreateViewModelValidator().Validate(new RoleCreateViewModel { Name = tooLongName }).Errors, "Name"));
        Assert.True(Rejects(new RoleCreateViewModelValidator().Validate(new RoleCreateViewModel { Name = "R", Description = tooLongDescription }).Errors, "Description"));
        Assert.False(Rejects(new RoleCreateViewModelValidator().Validate(new RoleCreateViewModel { Name = new string('a', RoleInputRules.NameMaxLength) }).Errors, "Name"));
        Assert.True(Rejects(new RoleEditViewModelValidator().Validate(new RoleEditViewModel { Name = tooLongName }).Errors, "Name"));
        Assert.True(Rejects(new RoleEditViewModelValidator().Validate(new RoleEditViewModel { Name = "R", Description = tooLongDescription }).Errors, "Description"));
        Assert.True(Rejects(new TenantRoleFormViewModelValidator().Validate(new TenantRoleFormViewModel { Name = tooLongName }).Errors, "Name"));
        Assert.True(Rejects(new TenantRoleFormViewModelValidator().Validate(new TenantRoleFormViewModel { Name = "R", Description = tooLongDescription }).Errors, "Description"));
    }
}
