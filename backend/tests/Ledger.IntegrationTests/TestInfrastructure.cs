using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Ledger.IntegrationTests;

/// <summary>
/// Hosts the API against a dedicated test database (ledger_test) and Redis DB 1,
/// so tests never touch the dev data. Requires the local docker postgres/redis.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public ApiFactory()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres",
            "Host=localhost;Port=5432;Database=ledger_test;Username=postgres;Password=postgres");
        Environment.SetEnvironmentVariable("ConnectionStrings__Redis",
            "localhost:6379,abortConnect=false,defaultDatabase=1");
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>;

public static class Http
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<(HttpResponseMessage Response, JsonElement Body)> SendJson(
        this HttpClient client, HttpMethod method, string url, object? body = null,
        Dictionary<string, string>? headers = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json);
        if (headers is not null)
            foreach (var (k, v) in headers) req.Headers.Add(k, v);
        var res = await client.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        var json = string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        return (res, json);
    }

    public static string Unique() => Guid.NewGuid().ToString("N")[..8];
}
