namespace KiraTakip.Services.Banking;

public interface IBankaHareketiParser
{
    string BankCode { get; }
    IEnumerable<ParsedBankTransaction> Parse(Stream csv);
}

public sealed record ParsedBankTransaction(BankTransaction Transaction, int SourceLine);
