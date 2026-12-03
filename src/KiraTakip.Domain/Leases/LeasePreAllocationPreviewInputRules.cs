namespace KiraTakip.Domain.Leases;

public static class LeasePreAllocationPreviewInputRules
{
    public const int MaxIds = 50;

    public static bool IsWithinMaxIds(int count) => count <= MaxIds;
}
