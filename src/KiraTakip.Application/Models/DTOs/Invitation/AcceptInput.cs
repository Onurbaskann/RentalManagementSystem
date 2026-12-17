namespace KiraTakip.Models.Dtos.Invitation;

public sealed record AcceptInput(string Token, string FullName, string Password, string PasswordConfirm);
