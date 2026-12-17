using KiraTakip.Data;
using KiraTakip.Domain.Pricing;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Pricing;

namespace KiraTakip.Services.Pricing;

public class ReferenceRateService(IReferenceRateRepository repository, IUnitOfWork uow) : IReferenceRateService
{
    private const string TypeField = "RateType";
    private const string YearField = "Year";
    private const string MonthField = "Month";
    private const string ValueField = "Value";

    public async Task<List<ReferenceRateDto>> GetListAsync(ListReferenceRatesInput input)
        => (await repository.GetListAsync(input.RateType)).Select(ToDto).ToList();

    public async Task<ReferenceRateDto?> GetAsync(GetReferenceRateInput input)
    {
        var entity = await repository.GetByIdAsync(input.Id);
        return entity == null ? null : ToDto(entity);
    }

    public async Task<decimal?> GetKdvRateAsync()
        => (await repository.FindAsync(ReferenceRateType.Kdv, null, null))?.Value;

    public async Task<decimal?> GetTufeRateAsync(GetTufeRateInput input)
        => (await repository.FindAsync(ReferenceRateType.TufeOrtalama12, input.Year, input.Month))?.Value;

    public Task<int> SaveAsync(SaveReferenceRateInput input)
        => uow.ExecuteInTransactionAsync(async _ =>
        {
            Validate(input);

            var entity = input.Id is { } id
                ? Guard.NotFound(await repository.GetByIdAsync(id), "Oran bulunamadı.")
                : null;

            var existing = await repository.FindAsync(input.RateType, input.Year, input.Month);
            Guard.InvalidField(
                existing != null && existing.Id != entity?.Id,
                input.RateType == ReferenceRateType.Kdv ? TypeField : MonthField,
                input.RateType == ReferenceRateType.Kdv
                    ? "KDV oranı zaten tanımlı; mevcut kaydı düzenleyin."
                    : "Bu yıl ve ay için TÜFE oranı zaten girilmiş.",
                "ReferenceRate.Duplicate");

            if (entity == null)
            {
                entity = new ReferenceRate();
                await repository.AddAsync(entity);
            }

            entity.RateType = input.RateType;
            entity.Year = input.Year;
            entity.Month = input.Month;
            entity.Value = input.Value;
            await uow.SaveChangesAsync();
            return entity.Id;
        });

    public async Task DeleteAsync(DeleteReferenceRateInput input)
    {
        var entity = Guard.NotFound(await repository.GetByIdAsync(input.Id), "Oran bulunamadı.");
        entity.IsDeleted = true;
        entity.IsActive = false;
        await uow.SaveChangesAsync();
    }

    private static void Validate(SaveReferenceRateInput input)
    {
        Guard.InvalidField(!ReferenceRateInputRules.IsValidType(input.RateType), TypeField, "Oran türü geçersiz.");
        Guard.InvalidField(
            !ReferenceRateInputRules.FitsColumn(input.Value) || !ReferenceRateInputRules.HasValidScale(input.Value),
            ValueField,
            $"Değer en fazla {ReferenceRateInputRules.ValueDecimalPlaces} ondalık basamaklı ve 99999,9999 değerini aşmayan bir sayı olmalıdır.");

        if (input.RateType == ReferenceRateType.Kdv)
        {
            Guard.InvalidField(input.Year != null, YearField, "KDV oranı için yıl girilmez.");
            Guard.InvalidField(input.Month != null, MonthField, "KDV oranı için ay girilmez.");
            Guard.InvalidField(
                !ReferenceRateInputRules.IsValidKdvValue(input.Value),
                ValueField,
                $"KDV oranı {ReferenceRateInputRules.KdvMin:0} ile {ReferenceRateInputRules.KdvMax:0} arasında olmalıdır.");
            return;
        }

        Guard.InvalidField(
            input.Year is not { } year || !RateScheduleInputRules.IsValidYear(year),
            YearField,
            $"Yıl {RateScheduleInputRules.YearMin} ile {RateScheduleInputRules.YearMax} arasında olmalıdır.");
        Guard.InvalidField(
            input.Month is not { } month || !ReferenceRateInputRules.IsValidMonth(month),
            MonthField,
            $"Ay {ReferenceRateInputRules.MonthMin} ile {ReferenceRateInputRules.MonthMax} arasında olmalıdır.");
    }

    private static ReferenceRateDto ToDto(ReferenceRate entity)
        => new(entity.Id, entity.RateType, entity.Year, entity.Month, entity.Value);
}
