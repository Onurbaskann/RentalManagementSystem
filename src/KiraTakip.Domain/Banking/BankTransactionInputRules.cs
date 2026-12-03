using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Banking;

public static class BankTransactionInputRules
{
    public const int DescriptionMaxLength = 500;
    public const int SenderIbanMaxLength = 50;
    public const int SenderInfoMaxLength = 200;

    public static bool IsValidDescription(string? description)
        => FieldRules.IsWithinMaxLength(description, DescriptionMaxLength);

    public static bool IsValidSenderIban(string? senderIban)
        => FieldRules.IsWithinMaxLength(senderIban, SenderIbanMaxLength);

    public static bool IsValidSenderInfo(string? senderInfo)
        => FieldRules.IsWithinMaxLength(senderInfo, SenderInfoMaxLength);
}
