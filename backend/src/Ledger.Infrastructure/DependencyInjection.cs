using Ledger.Application.Interfaces;
using Ledger.Infrastructure.Persistence;
using Ledger.Infrastructure.Redis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Ledger.Infrastructure;

public static class DependencyInjection
{
    public const string DefaultPostgres = "Host=localhost;Port=5432;Database=ledger_db;Username=postgres;Password=postgres";
    public const string DefaultRedis = "localhost:6379,abortConnect=false";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Precedence: ConnectionStrings__X env var, then X_CONNECTION_STRING env var, then appsettings.
        var postgres = Resolve("ConnectionStrings__Postgres", "POSTGRES_CONNECTION_STRING",
            configuration.GetConnectionString("Postgres"), DefaultPostgres);
        var redis = Resolve("ConnectionStrings__Redis", "REDIS_CONNECTION_STRING",
            configuration.GetConnectionString("Redis"), DefaultRedis);

        services.AddDbContext<LedgerDbContext>(o => o.UseNpgsql(postgres));

        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });

        services.AddSingleton<ICacheService, RedisCacheService>();
        services.AddSingleton<IDistributedLockService, RedisDistributedLockService>();
        services.AddSingleton<IIdempotencyService, RedisIdempotencyService>();

        return services;
    }

    private static string Resolve(string primaryEnv, string fallbackEnv, string? configured, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(primaryEnv);
        if (string.IsNullOrWhiteSpace(value)) value = Environment.GetEnvironmentVariable(fallbackEnv);
        if (string.IsNullOrWhiteSpace(value)) value = configured;
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
