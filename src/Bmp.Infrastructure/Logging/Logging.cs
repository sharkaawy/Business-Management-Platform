using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Bmp.Infrastructure.Logging;

/// <summary>
/// What may never reach a log file: passwords, keys, tokens, authorization headers, connection-string credentials
/// (OWASP A09, plan phase 13). Applied to every property and to the exception text just before a line is written.
/// </summary>
public static partial class LogRedaction
{
    public const string Mask = "***";

    private static readonly string[] SensitiveNames =
        ["password", "pwd", "secret", "token", "authorization", "cookie", "apikey", "signingkey", "connectionstring", "privatekey", "webhooksecret"];

    public static bool IsSensitiveName(string name) => SensitiveNames.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        text = Pair().Replace(text, m => m.Groups[1].Value + m.Groups[2].Value + Mask);
        text = Bearer().Replace(text, "Bearer " + Mask);
        text = Jwt().Replace(text, Mask);
        return text;
    }

    // password=abc; Password: abc; "token":"abc"; secret = abc  (stops at ; , whitespace or a quote)
    [GeneratedRegex(@"(?i)\b(password|pwd|secret|token|apikey|api_key|signingkey|authorization|webhooksecret)(""?\s*[=:]\s*""?)[^;,\s""']+")]
    private static partial Regex Pair();

    [GeneratedRegex(@"(?i)Bearer\s+[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex Bearer();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*")]
    private static partial Regex Jwt();

    internal static LogEventPropertyValue Redact(LogEventPropertyValue value) => value switch
    {
        ScalarValue { Value: string s } => new ScalarValue(Redact(s)),
        StructureValue structure => new StructureValue(
            structure.Properties.Select(p => new LogEventProperty(p.Name, IsSensitiveName(p.Name) ? new ScalarValue(Mask) : Redact(p.Value))), structure.TypeTag),
        SequenceValue sequence => new SequenceValue(sequence.Elements.Select(Redact)),
        DictionaryValue dictionary => new DictionaryValue(dictionary.Elements.Select(e =>
            new KeyValuePair<ScalarValue, LogEventPropertyValue>(e.Key, e.Key.Value is string key && IsSensitiveName(key) ? new ScalarValue(Mask) : Redact(e.Value)))),
        _ => value,
    };
}

/// <summary>An exception as the log shows it: the original type and message and stack, with secrets masked.</summary>
internal sealed class RedactedException : Exception
{
    private readonly string _text;

    public RedactedException(string type, string text)
        : base(text)
    {
        _text = type + ": " + text;
    }

    public override string ToString() => _text;
}

internal sealed class RedactingSink(ILogEventSink inner) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        var properties = logEvent.Properties.Select(p =>
            new LogEventProperty(p.Key, LogRedaction.IsSensitiveName(p.Key) ? new ScalarValue(LogRedaction.Mask) : LogRedaction.Redact(p.Value)));
        var exception = logEvent.Exception is null
            ? null
            : new RedactedException(logEvent.Exception.GetType().FullName ?? "Exception", LogRedaction.Redact(logEvent.Exception.ToString()));

        inner.Emit(new LogEvent(logEvent.Timestamp, logEvent.Level, exception, logEvent.MessageTemplate, properties, logEvent.TraceId ?? default, logEvent.SpanId ?? default));
    }
}

public static class LoggingRegistration
{
    /// <summary>
    /// Rolling daily file log with secrets masked. The folder comes from <c>Logging:File:Path</c> (default <c>logs</c> under the
    /// application); 30 files are kept. Outside Development the console provider is removed so nothing unmasked is written anywhere.
    /// </summary>
    public static IHostApplicationBuilder AddBmpLogging(this IHostApplicationBuilder builder, string application)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(application);

        var folder = builder.Configuration["Logging:File:Path"] ?? "logs";
        var minimum = Enum.TryParse<LogEventLevel>(builder.Configuration["Logging:LogLevel:Default"], ignoreCase: true, out var level) ? level : LogEventLevel.Information;

        var file = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.File(
                Path.Combine(folder, application + "-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 30,
                fileSizeLimitBytes: 50_000_000,
                rollOnFileSizeLimit: true,
                shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext} {Message:lj} {Properties:j}{NewLine}{Exception}")
            .CreateLogger();

        if (!builder.Environment.IsDevelopment())
        {
            builder.Logging.ClearProviders();
        }

        builder.Services.AddSerilog(configuration => configuration
            .MinimumLevel.Is(minimum)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .Enrich.WithProperty("Application", application)
            .WriteTo.Sink(new RedactingSink(file)), writeToProviders: builder.Environment.IsDevelopment());
        return builder;
    }
}
