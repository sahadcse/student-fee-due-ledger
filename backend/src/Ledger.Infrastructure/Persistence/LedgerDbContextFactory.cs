using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ledger.Infrastructure.Persistence;

/// <summary>Used only by `dotnet ef` tooling.</summary>
internal sealed class LedgerDbContextFactory : IDesignTimeDbContextFactory<LedgerDbContext>
{
    public LedgerDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("POSTGRES_CONNECTION_STRING")
                 ?? "Host=localhost;Port=5432;Database=ledger_db;Username=postgres;Password=postgres";
        var options = new DbContextOptionsBuilder<LedgerDbContext>().UseNpgsql(cs).Options;
        return new LedgerDbContext(options);
    }
}
