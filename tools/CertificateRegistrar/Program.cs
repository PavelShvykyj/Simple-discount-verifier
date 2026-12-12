using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure;
using Microsoft.Extensions.Options;
using SimpleDiscountVerifier.Api.Application.Certificates;
using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Domain.Certificates;
using SimpleDiscountVerifier.Api.Infrastructure.Options;
using SimpleDiscountVerifier.Api.Infrastructure.Storage;

if (args is ["--help"])
{
    PrintUsage();
    return 0;
}

if (args is not ["--input", var path])
{
    PrintUsage();
    return 1;
}

try
{
    var certificates = await ReadInputAsync(path);
    var storageOptions = new StorageOptions
    {
        AppStorageConnectionString = Environment.GetEnvironmentVariable("AppStorageConnectionString") ?? "",
        CertificateHistoryTableName = Environment.GetEnvironmentVariable("CertificateHistoryTableName") ?? ""
    };
    var repository = new AzureTableCertificateHistoryRepository(new TableClientProvider(Options.Create(storageOptions)));

    var exitCode = 0;
    foreach (var (code, nominal) in certificates)
    {
        if (!await RegisterAsync(repository, code, nominal))
            exitCode = 1;
    }

    return exitCode;
}
catch (RequestFailedException exception)
{
    Console.Error.WriteLine($"Table Storage request failed (HTTP {exception.Status}, {exception.ErrorCode}).");
    return 1;
}
catch (ArgumentException)
{
    Console.Error.WriteLine("Invalid input path or Table Storage configuration.");
    return 1;
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
    or JsonException or InvalidDataException or InvalidOperationException or FormatException)
{
    Console.Error.WriteLine(exception is FormatException
        ? "Invalid Table Storage configuration."
        : exception.Message);
    return 1;
}

static void PrintUsage() =>
    Console.WriteLine("Usage: dotnet run --project tools/CertificateRegistrar -- --input <file.json>");

static async Task<List<(string Code, decimal Nominal)>> ReadInputAsync(string path)
{
    await using var stream = File.OpenRead(path);
    var options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false
    };
    var entries = await JsonSerializer.DeserializeAsync<CertificateInput?[]>(stream, options);
    if (entries is not { Length: > 0 })
        throw new InvalidDataException("Input must be a non-empty JSON array of certificates.");

    var certificates = new List<(string Code, decimal Nominal)>(entries.Length);
    for (var index = 0; index < entries.Length; index++)
    {
        var code = entries[index]?.Code;
        if (code is not { Length: > 0 and <= 1024 }
            || code.IndexOfAny(['/', '\\', '#', '?']) >= 0
            || code.Any(char.IsControl))
        {
            throw new InvalidDataException($"Entry {index + 1}: code must be a valid non-empty Azure Table partition key.");
        }

        var nominalText = entries[index]?.Nominal;
        if (nominalText is null || !Regex.IsMatch(nominalText, @"\A[0-9]+(?:\.[0-9]{1,2}0*)?\z")
            || !decimal.TryParse(nominalText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var nominal)
            || nominal <= 0 || nominal > long.MaxValue / 100m)
        {
            throw new InvalidDataException($"Entry {index + 1}: nominal must be a positive decimal string representable in Int64 hundredths.");
        }

        certificates.Add((code, nominal));
    }

    return certificates;
}

static async Task<bool> RegisterAsync(ICertificateHistoryRepository repository, string code, decimal nominal)
{
    var current = await repository.GetCurrentAsync(code, CancellationToken.None);
    if (current is null)
    {
        var initial = new CertificateHistoryRecord(code, nominal, CertificateStateVersion.RegistrationKey,
            DateTimeOffset.UtcNow, new CertificateState.AtBranch());
        if (await repository.InsertAsync(initial, CancellationToken.None) == StorageWriteResult.Created)
        {
            Console.WriteLine($"{JsonSerializer.Serialize(code)}: registered");
            return true;
        }

        current = await repository.GetCurrentAsync(code, CancellationToken.None);
        if (current is null)
            throw new InvalidOperationException("The registration key was taken, but the current record could not be read.");
    }

    if (current.Nominal == nominal)
    {
        Console.WriteLine($"{JsonSerializer.Serialize(code)}: already registered");
        return true;
    }

    Console.Error.WriteLine($"{JsonSerializer.Serialize(code)}: nominal conflict");
    return false;
}

internal sealed record CertificateInput(string? Code, string? Nominal);
