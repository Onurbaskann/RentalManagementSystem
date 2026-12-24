using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Models.ViewModels;

public class UpdateLeaseDueDateViewModel
{
    public int PaymentGraceDays { get; set; }
    public string? Description { get; set; }
}

public class UpdateLeasePerformanceBondViewModel
{
    public decimal? PerformanceBondAmount { get; set; }
}

public class SkipTufeIncreaseViewModel
{
    public DateTime AnniversaryDate { get; set; }
}

public class ApplyTufeIncreaseViewModel
{
    public DateTime AnniversaryDate { get; set; }

    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? ProtectedSignature { get; set; }
}

public class RegenerateLeaseViewModel
{
    public DateTime StartDate { get; set; }
    public List<LeaseRateDecisionFormModel> RateDecisions { get; set; } = [];

    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? ProtectedSignature { get; set; }
}

public class CalculateRentIncreaseViewModel
{
    public decimal CurrentAmount { get; set; }
    public decimal? InflationRate { get; set; }
    public bool ApplyVat { get; set; }
    public decimal? VatRate { get; set; }
}

/// <summary>Ağaç seçici GET sorgusu (kök başına).</summary>
public class GetLeaseSpaceTreeViewModel
{
    public int RootId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int? TenantId { get; set; }
    public int? LeaseId { get; set; }
}

/// <summary>Taslak açılınca dönüşecek / kaldırılacak ön tahsis önizlemesi GET sorgusu.</summary>
public class GetLeasePreAllocationPreviewViewModel
{
    public List<int> SpaceIds { get; set; } = [];
    public List<int> TenantIds { get; set; } = [];
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

public class GetLeaseExtensionPreviewViewModel
{
    public int LeaseId { get; set; }
    public DateTime NewEndDate { get; set; }
}

public class GetLeaseGroupExtensionPreviewViewModel
{
    public int GroupId { get; set; }
    public DateTime NewEndDate { get; set; }
}

public class GetRegenerationPreviewViewModel
{
    public int LeaseId { get; set; }
    public DateTime StartDate { get; set; }
}

public class GetDefaultLeaseLineItemsViewModel
{
    public int SpaceId { get; set; }
    public int TenantId { get; set; }
    public DateTime StartDate { get; set; }
    public int? LeaseId { get; set; }
    public BillingPeriod BillingPeriod { get; set; } = BillingPeriod.Monthly;
}
