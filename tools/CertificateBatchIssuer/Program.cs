using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

const int minNumber = 1_000;
const int maxNumber = 999_999;
const int maxCount = maxNumber - minNumber + 1;

var culture = CultureInfo.InvariantCulture;
var json = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    AllowDuplicateProperties = false,
    WriteIndented = true
};

try
{
    switch (args)
    {
        case ["issue", var catalog, var countText, var nominalText]:
            if (!TryParsePositiveInt(countText, out var count) || count > maxCount)
                throw new ArgumentException($"Count must be between 1 and {maxCount}.");
            if (!TryParseNominal(nominalText, out var nominal))
                throw new ArgumentException("Nominal must be a positive decimal string representable in Int64 hundredths.");

            catalog = Path.GetFullPath(catalog);
            Directory.CreateDirectory(catalog);
            var latest = 0;
            foreach (var file in Directory.EnumerateFiles(catalog, "batch-*.json"))
            {
                var fileName = Path.GetFileNameWithoutExtension(file);
                if (!TryParseBatch(fileName["batch-".Length..], out var existing))
                    throw new InvalidDataException($"Invalid catalog file name: {Path.GetFileName(file)}.");

                latest = Math.Max(latest, existing);
            }

            var next = checked(latest + 1);
            var numbers = Enumerable.Range(minNumber, maxCount).ToArray();
            Random.Shared.Shuffle(numbers);
            var certificates = numbers.Take(count)
                .Select(number => new BatchCertificate(number, FormatCode(next, number)))
                .ToArray();
            var batch = new CertificateBatch(next, nominal.ToString("F2", culture), certificates);
            var batchPath = BatchPath(catalog, next);
            WriteFile(batchPath, stream => JsonSerializer.Serialize(stream, batch, json), overwrite: false);
            Console.WriteLine($"Batch {next} saved: {batchPath}");
            try
            {
                Export(catalog, batch);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Batch {next} is saved. Retry the export with: export \"{catalog}\" {next}");
                throw;
            }

            return 0;

        case ["export", var catalog, var batchText]:
            if (!TryParseBatch(batchText, out var batchNumber))
                throw new ArgumentException("Batch must be a positive integer without leading zeros.");

            catalog = Path.GetFullPath(catalog);
            using (var stream = File.OpenRead(BatchPath(catalog, batchNumber)))
            {
                var saved = JsonSerializer.Deserialize<CertificateBatch>(stream, json);
                ValidateBatch(saved, batchNumber);
                Export(catalog, saved!);
            }

            return 0;

        default:
            Console.WriteLine("Usage:");
            Console.WriteLine("  dotnet run --project tools/CertificateBatchIssuer -- issue <catalog> <count> <nominal>");
            Console.WriteLine("  dotnet run --project tools/CertificateBatchIssuer -- export <catalog> <batch>");
            return args is ["--help"] ? 0 : 1;
    }
}
catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException
    or JsonException or InvalidDataException or OverflowException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

bool TryParsePositiveInt(string text, out int value) =>
    int.TryParse(text, NumberStyles.None, culture, out value) && value > 0;

bool TryParseBatch(string text, out int value) =>
    TryParsePositiveInt(text, out value) && text == value.ToString(culture);

bool TryParseNominal(string? text, out decimal value)
{
    value = 0;
    return text is not null && Regex.IsMatch(text, @"\A[0-9]+(?:\.[0-9]{1,2}0*)?\z")
        && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, culture, out value)
        && value > 0 && value <= long.MaxValue / 100m;
}

string FormatCode(int batch, int number)
{
    var prefix = batch.ToString(culture);
    var paddedNumber = number.ToString("D6", culture);
    var digits = prefix + paddedNumber;
    var sum = 0;
    var doubleDigit = true;
    for (var index = digits.Length - 1; index >= 0; index--)
    {
        var digit = digits[index] - '0';
        if (doubleDigit)
        {
            digit *= 2;
            if (digit > 9)
                digit -= 9;
        }

        sum += digit;
        doubleDigit = !doubleDigit;
    }

    return $"GC{prefix}-{paddedNumber}{(10 - sum % 10) % 10}";
}

string BatchPath(string catalog, int batch) =>
    Path.Combine(catalog, $"batch-{batch.ToString(culture)}.json");

void ValidateBatch(CertificateBatch? batch, int expectedBatch)
{
    if (batch is null || batch.Batch != expectedBatch
        || !TryParseNominal(batch.Nominal, out var nominal) || batch.Nominal != nominal.ToString("F2", culture)
        || batch.Certificates is not { Length: > 0 and <= maxCount })
    {
        throw new InvalidDataException($"Invalid saved batch {expectedBatch}.");
    }

    var numbers = new HashSet<int>();
    foreach (var certificate in batch.Certificates)
    {
        if (certificate is null || certificate.Number is < minNumber or > maxNumber
            || !numbers.Add(certificate.Number) || certificate.Code != FormatCode(batch.Batch, certificate.Number))
        {
            throw new InvalidDataException($"Invalid or duplicate certificate in saved batch {expectedBatch}.");
        }
    }
}

void Export(string catalog, CertificateBatch batch)
{
    var batchText = batch.Batch.ToString(culture);
    var printPath = Path.Combine(catalog, $"print-{batchText}.csv");
    var registrarPath = Path.Combine(catalog, $"register-{batchText}.json");
    WriteFile(printPath, stream =>
    {
        using var writer = new StreamWriter(stream, leaveOpen: true) { NewLine = "\r\n" };
        writer.WriteLine("visibleNumber,qrCode,nominal");
        foreach (var certificate in batch.Certificates)
            writer.WriteLine($"{batchText}-{certificate.Number.ToString(culture)},{certificate.Code},{batch.Nominal}");
    }, overwrite: true);
    WriteFile(registrarPath, stream =>
    {
        var entries = batch.Certificates.Select(certificate => new { certificate.Code, batch.Nominal });
        JsonSerializer.Serialize(stream, entries, json);
    }, overwrite: true);

    Console.WriteLine($"Print CSV: {printPath}");
    Console.WriteLine($"Registrar JSON: {registrarPath}");
}

static void WriteFile(string path, Action<Stream> write, bool overwrite)
{
    var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        using (var stream = File.Open(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, path, overwrite);
    }
    finally
    {
        File.Delete(temporaryPath);
    }
}

internal sealed record CertificateBatch(int Batch, string Nominal, BatchCertificate[] Certificates);
internal sealed record BatchCertificate(int Number, string Code);
