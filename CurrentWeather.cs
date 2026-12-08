using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace NaturalLifeWallpaper;

internal sealed record CurrentWeather(
    DateTimeOffset ObservedAt, double Temperature, int Code, double Rain, double Showers, double Snowfall,
    bool? IsDay, double? ApparentTemperature, double? Humidity, double? WindSpeed, double? SnowDepth)
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    public bool IsRainy => Rain > 0 || Showers > 0 || Code is >= 51 and <= 67 or >= 80 and <= 82;
    public bool IsSnowy => Snowfall > 0 || Code is >= 71 and <= 77 or 85 or 86;
    public bool HasSnowOnGround => SnowDepth >= 0.01; // A API retorna a profundidade em metros.
    public bool IsRainyOrCloudy => IsRainy || Code is 2 or 3 or >= 95;

    public string Symbol => this switch
    {
        { Code: >= 95 } => "ϟ",
        { IsSnowy: true } => "❄",
        { IsRainy: true } => "☂",
        { Code: 0, IsDay: false } => "☾",
        { Code: 0 } => "☀",
        { Code: 1 or 2 } => "⛅",
        { Code: 3 } => "☁",
        { Code: 45 or 48 } => "≋",
        _ => "·"
    };

    public string Condition => Code switch
    {
        >= 95 => "Trovoadas",
        _ when IsRainy && IsSnowy => "Chuva e neve",
        _ when IsSnowy => "Neve",
        _ when IsRainy => "Chuva",
        0 => "Céu limpo",
        1 or 2 => "Parcialmente nublado",
        3 => "Nublado",
        45 or 48 => "Nevoeiro",
        _ => "Condição indisponível"
    };

    public string Label => $"{FormatTemperature(Temperature)} · {Condition}";

    public static string FormatTemperature(double value) => $"{value.ToString("0.#", Portuguese)} °C";

    public static async Task<Dictionary<CatalogItem, CurrentWeather>> FetchAsync(
        HttpClient client, IReadOnlyList<CatalogItem> catalog, CancellationToken cancellation)
    {
        var result = new Dictionary<CatalogItem, CurrentWeather>();
        var locations = catalog.Where(item => item.Latitude is >= -90 and <= 90
                                               && item.Longitude is >= -180 and <= 180);

        foreach (var batch in locations.Chunk(25))
        {
            string latitudes = string.Join(",", batch.Select(item => item.Latitude!.Value.ToString(CultureInfo.InvariantCulture)));
            string longitudes = string.Join(",", batch.Select(item => item.Longitude!.Value.ToString(CultureInfo.InvariantCulture)));
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={latitudes}&longitude={longitudes}"
                + "&current=temperature_2m,weather_code,rain,showers,snowfall,is_day,apparent_temperature,relative_humidity_2m,wind_speed_10m,snow_depth"
                + "&timeformat=unixtime&wind_speed_unit=kmh";

            using var response = await client.GetAsync(url, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation).ConfigureAwait(false);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() == batch.Length)
            {
                for (int index = 0; index < batch.Length; index++)
                    AddReading(batch[index], root[index], result);
            }
            else if (root.ValueKind == JsonValueKind.Object && batch.Length == 1)
            {
                AddReading(batch[0], root, result);
            }
            else
            {
                throw new JsonException("Resposta meteorológica incompatível com o catálogo.");
            }
        }

        return result;
    }

    private static void AddReading(CatalogItem item, JsonElement payload, Dictionary<CatalogItem, CurrentWeather> result)
    {
        if (!payload.TryGetProperty("current", out var current) || current.ValueKind != JsonValueKind.Object
            || !Number(current, "time", out double time)
            || !Number(current, "temperature_2m", out double temperature)
            || !Number(current, "weather_code", out double code)
            || !Number(current, "rain", out double rain)
            || !Number(current, "showers", out double showers)
            || !Number(current, "snowfall", out double snowfall)
            || time is < 0 or > 253402300799)
            return;

        bool? isDay = Number(current, "is_day", out double daylight) && daylight is 0 or 1
            ? daylight == 1
            : null;
        result[item] = new(DateTimeOffset.FromUnixTimeSeconds((long)time), temperature, (int)code, rain, showers, snowfall,
            isDay, OptionalNumber(current, "apparent_temperature"), OptionalNumber(current, "relative_humidity_2m"),
            OptionalNumber(current, "wind_speed_10m"), OptionalNumber(current, "snow_depth"));
    }

    private static double? OptionalNumber(JsonElement element, string name) =>
        Number(element, name, out double value) ? value : null;

    private static bool Number(JsonElement element, string name, out double value)
    {
        value = default;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out value) && double.IsFinite(value);
    }
}
