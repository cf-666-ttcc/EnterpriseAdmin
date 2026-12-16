using EnterpriseAdmin.Api.Modules.Profile.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed partial class AppDbContext
{
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();
}
