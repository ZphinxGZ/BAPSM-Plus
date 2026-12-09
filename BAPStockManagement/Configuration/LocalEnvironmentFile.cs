using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;

namespace BAPStockManagement.Configuration;

internal static class LocalEnvironmentFile
{
    public static void AddLocalEnvironmentFile(this WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment())
        {
            return;
        }

        var path = Path.Combine(builder.Environment.ContentRootPath, ".env");
        using var localSettings = new ConfigurationManager();
        try
        {
            using var stream = File.OpenRead(path);
            localSettings.AddIniStream(stream);
        }
        catch (FileNotFoundException)
        {
            return;
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(
                "The local .env file could not be parsed. Use one KEY=VALUE setting per line and remove duplicate keys.");
        }

        var settings = localSettings.AsEnumerable()
            .Where(setting => setting.Value is not null)
            .Select(setting => new KeyValuePair<string, string?>(
                setting.Key.Replace("__", ":", StringComparison.Ordinal), setting.Value));

        var sources = builder.Configuration.Sources;
        var developmentSettings = sources.OfType<JsonConfigurationSource>()
            .First(source => source.Path == "appsettings.Development.json");
        sources.Insert(sources.IndexOf(developmentSettings) + 1, new MemoryConfigurationSource
        {
            InitialData = settings.ToArray()
        });
    }
}
