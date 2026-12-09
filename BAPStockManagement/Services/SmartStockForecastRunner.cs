using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace BAPStockManagement.Services;

public sealed record SmartStockForecastInput(
    DateOnly StartWeek, DateOnly ForecastWeek, IReadOnlyDictionary<string, double?[]> History);

public sealed record SmartStockForecast(string Model, double Quantity);

public sealed record SmartStockForecastResult(
    IReadOnlyDictionary<string, SmartStockForecast> Predictions, string? FailureMessage = null);

public sealed class SmartStockForecastRunner(
    IWebHostEnvironment environment,
    IConfiguration configuration,
    IMemoryCache cache,
    ILogger<SmartStockForecastRunner> logger)
{
    private const int DefaultTimeoutSeconds = 120;
    private const string TimeoutKey = "SmartStockForecast:TimeoutSeconds";
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _forecastLock = new(1, 1);

    public async Task<SmartStockForecastResult> PredictAsync(
        SmartStockForecastInput input, CancellationToken cancellationToken)
    {
        var request = JsonSerializer.SerializeToUtf8Bytes(input, JsonOptions);
        var key = nameof(SmartStockForecastRunner) + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(request));
        await _forecastLock.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGetValue<SmartStockForecastResult>(key, out var cached) && cached != null)
            {
                logger.LogInformation("Smart Stock forecast cache hit for {ForecastWeek}", input.ForecastWeek);
                return cached;
            }

            var result = await RunAsync(request, cancellationToken);
            cache.Set(key, result, result.Predictions.Count == input.History.Count
                ? TimeSpan.FromHours(1)
                : TimeSpan.FromMinutes(1));
            return result;
        }
        finally
        {
            _forecastLock.Release();
        }
    }

    private async Task<SmartStockForecastResult> RunAsync(
        byte[] request, CancellationToken cancellationToken)
    {
        var script = Path.Combine(environment.ContentRootPath, "Forecasting", "predict.py");
        if (!File.Exists(script))
        {
            logger.LogWarning("Smart Stock forecast worker script is missing at {ScriptPath}", script);
            return Unavailable("เว็บยังไม่มีไฟล์รันโมเดลพยากรณ์");
        }
        var startInfo = new ProcessStartInfo
        {
            FileName = GetPythonExecutable(),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(script);
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        using var process = new Process { StartInfo = startInfo };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var timeoutSeconds = GetTimeoutSeconds();
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var elapsed = Stopwatch.StartNew();
        logger.LogInformation("Starting Smart Stock forecast worker with timeout {TimeoutSeconds}s and payload {PayloadBytes} bytes",
            timeoutSeconds, request.Length);

        try
        {
            timeout.Token.ThrowIfCancellationRequested();
            process.Start();
            using var stdout = process.StandardOutput;
            using var stderr = process.StandardError;
            var output = stdout.ReadToEndAsync(timeout.Token);
            var errors = stderr.ReadToEndAsync(timeout.Token);
            var input = WriteRequestAsync(process.StandardInput.BaseStream, request, timeout.Token);
            var exit = process.WaitForExitAsync(timeout.Token);
            var completion = Task.WhenAll(output, errors, input, exit);
            try
            {
                // Bound the wait even if the underlying pipe write cannot be canceled immediately.
                await completion.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                TryStop(process);
                // Observe pending pipe tasks after terminating the worker without extending the request.
                _ = completion.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                throw;
            }

            var diagnostics = await errors;
            if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(diagnostics))
            {
                logger.LogWarning("Smart Stock forecast worker exit code {ExitCode} after {ElapsedMilliseconds} ms. Python stderr: {Diagnostics}",
                    process.ExitCode, elapsed.ElapsedMilliseconds, diagnostics);
            }

            if (process.ExitCode != 0)
            {
                return Unavailable("Python รันโมเดลไม่สำเร็จ กรุณาตรวจสอบเวอร์ชันและแพ็กเกจบนเครื่องที่รันเว็บ");
            }
            if (await input is IOException inputError)
            {
                throw inputError;
            }

            var predictions = JsonSerializer.Deserialize<Dictionary<string, SmartStockForecast>>(await output, JsonOptions) ?? [];
            logger.LogInformation("Smart Stock forecast worker returned {PredictedSegmentCount} segments in {ElapsedMilliseconds} ms",
                predictions.Count, elapsed.ElapsedMilliseconds);
            return new(predictions);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Smart Stock forecast worker timed out after {ElapsedMilliseconds} ms (configured timeout {TimeoutSeconds}s)",
                elapsed.ElapsedMilliseconds, timeoutSeconds);
            return Unavailable("โมเดลใช้เวลาพยากรณ์เกินกำหนด กรุณาลองอีกครั้ง");
        }
        catch (Win32Exception error)
        {
            logger.LogWarning(error, "Could not start Smart Stock Python executable {Executable} after {ElapsedMilliseconds} ms",
                startInfo.FileName, elapsed.ElapsedMilliseconds);
            return Unavailable("เว็บเปิด Python สำหรับพยากรณ์ไม่ได้ กรุณาตรวจสอบการตั้งค่า Python ของเว็บ");
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            logger.LogWarning(error, "Smart Stock forecast worker I/O or JSON failure after {ElapsedMilliseconds} ms",
                elapsed.ElapsedMilliseconds);
            return Unavailable("เว็บอ่านผลจากโมเดลพยากรณ์ไม่ได้");
        }
        finally
        {
            TryStop(process);
        }
    }

    private static async Task<IOException?> WriteRequestAsync(Stream input, byte[] request, CancellationToken cancellationToken)
    {
        try
        {
            // Closing the pipe signals EOF to json.load. Writing bytes bypasses text buffering and BOMs.
            await using (input)
            {
                await input.WriteAsync(request.AsMemory(), cancellationToken);
            }
            return null;
        }
        catch (IOException error)
        {
            return error;
        }
    }

    private int GetTimeoutSeconds()
    {
        var configured = configuration[TimeoutKey];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return DefaultTimeoutSeconds;
        }
        if (int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) &&
            seconds > 0 && TimeSpan.FromSeconds(seconds).TotalMilliseconds <= uint.MaxValue - 1)
        {
            return seconds;
        }

        logger.LogWarning("Invalid {ConfigurationKey}; using {TimeoutSeconds}s", TimeoutKey, DefaultTimeoutSeconds);
        return DefaultTimeoutSeconds;
    }

    private string GetPythonExecutable()
    {
        var configured = configuration["SmartStockForecast:PythonExecutable"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var windows = OperatingSystem.IsWindows();
        var local = windows
            ? Path.Combine(environment.ContentRootPath, "obj", "forecast-env", "Scripts", "python.exe")
            : Path.Combine(environment.ContentRootPath, "obj", "forecast-env", "bin", "python");
        if (File.Exists(local))
        {
            return local;
        }
        return windows ? "python" : "python3";
    }

    private static SmartStockForecastResult Unavailable(string message) => new(
        new Dictionary<string, SmartStockForecast>(), message);

    private static void TryStop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process failed to start or already exited.
        }
        catch (Win32Exception)
        {
            // The process may have exited between the check and termination.
        }
    }
}
