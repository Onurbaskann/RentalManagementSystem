using KiraTakip.Models.Dtos.Home;

namespace KiraTakip.Services.Interfaces.Home;

public interface IHomeDashboardService
{
    Task<HomeDashboardDto> GetDashboardAsync(GetHomeDashboardInput input);
}
