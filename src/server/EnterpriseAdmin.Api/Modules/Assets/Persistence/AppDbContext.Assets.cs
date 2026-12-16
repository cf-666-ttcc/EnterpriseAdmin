using EnterpriseAdmin.Api.Modules.Assets.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed partial class AppDbContext
{
    public DbSet<AssetItem> Assets => Set<AssetItem>();
}
