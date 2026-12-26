#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace QuickCode.Messaging;

/// <summary>The only place that reads provider settings. Replace it to use another secret store.</summary>
public interface ISecretSource
{
    string? Get(string key);
}

/// <summary>Environment variables, user secrets and appsettings. <c>KEY_BASE64</c> carries values a deploy tool cannot pass as is.</summary>
public sealed class ConfigurationSecretSource(IConfiguration configuration) : ISecretSource
{
    public string? Get(string key)
    {
        if (Read(key) is { } value) return value;
        return Read(key + "_BASE64") is { } encoded && encoded != Unset ? Encoding.UTF8.GetString(Convert.FromBase64String(encoded)).Trim() : null;
    }

    /// <summary>Written by a deploy to clear a value the service had before.</summary>
    private const string Unset = "-";

    // Values from a local env file are loaded after the configuration is built.
    private string? Read(string key) => new[] { configuration[key], Environment.GetEnvironmentVariable(key) }
        .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}

public sealed record FieldCondition(string Field, string[] In);

public sealed record SettingField(string Key, string Label, bool Secret, bool Required, string? Pattern = null,
    string[]? Allowed = null, string? Default = null, FieldCondition? RequiredWhen = null, bool Generated = false,
    string? Help = null, string? Example = null);

public sealed record ProviderDefinition(string Key, string ProviderType, string Label, string? Docs, SettingField[] Fields);

/// <summary>secrets.json. It names settings and never holds values.</summary>
public sealed record MessagingManifest(string Module, string Channel, string Prefix, int AccountsPerProvider,
    SettingField[] Settings, ProviderDefinition[] Providers)
{
    public static MessagingManifest Parse(string json) =>
        JsonSerializer.Deserialize<MessagingManifest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidDataException("Empty secrets.json.");

    /// <summary>TWILIO, TWILIO_2. Account names outside this list are never read.</summary>
    public IEnumerable<(string Name, ProviderDefinition Provider)> Accounts() => Providers.SelectMany(p =>
        Enumerable.Range(1, Math.Max(1, AccountsPerProvider)).Select(i => (i == 1 ? p.Key : $"{p.Key}_{i}", p)));

    /// <summary>Fields that are missing or malformed. Returns names only.</summary>
    public static IReadOnlyList<string> Problems(IEnumerable<SettingField> fields, Func<string, string?> read)
    {
        var all = fields.ToArray();
        string? Value(string key) => read(key) is { Length: > 0 } v ? v : all.FirstOrDefault(f => f.Key == key)?.Default;
        return all.Where(f =>
        {
            var value = Value(f.Key);
            if (string.IsNullOrWhiteSpace(value))
                return !f.Generated && (f.Required || (f.RequiredWhen is { } c && c.In.Contains(Value(c.Field))));
            return (f.Allowed is { } allowed && !allowed.Contains(value)) || (f.Pattern is { } p && !Regex.IsMatch(value, p));
        }).Select(f => f.Key).ToArray();
    }
}

/// <summary>One provider account. It can read only the fields its provider declares.</summary>
public sealed class ProviderAccount(string name, string prefix, ProviderDefinition provider, ISecretSource source)
{
    public string Name => name;
    public string ProviderType => provider.ProviderType;
    public string Label => provider.Label;

    public string? this[string field]
    {
        get
        {
            var definition = provider.Fields.FirstOrDefault(f => f.Key == field)
                ?? throw new InvalidOperationException($"{provider.Key} does not declare {field}.");
            return source.Get($"{prefix}_{name}_{field}") ?? definition.Default;
        }
    }

    public string Require(string field) => this[field] ?? throw new InvalidOperationException($"{prefix}_{name}_{field} is not configured.");

    public IReadOnlyList<string> Problems() =>
        MessagingManifest.Problems(provider.Fields, f => source.Get($"{prefix}_{name}_{f}")).Select(f => $"{prefix}_{name}_{f}").ToArray();
}

public sealed class MessagingSettings
{
    private readonly ISecretSource source;

    public MessagingSettings(MessagingManifest manifest, ISecretSource source)
    {
        Manifest = manifest;
        this.source = source;
        var active = (Get("PROFILES") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var known = manifest.Accounts().ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        UnknownAccounts = active.Where(a => !known.ContainsKey(a)).ToArray();
        Accounts = active.Where(known.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(a => new ProviderAccount(known[a].Name, manifest.Prefix, known[a].Provider, source)).ToArray();
    }

    public MessagingManifest Manifest { get; }
    public IReadOnlyList<ProviderAccount> Accounts { get; }
    public IReadOnlyList<string> UnknownAccounts { get; }
    public bool IsSms => Manifest.Channel == "SMS";
    public bool Failover => Get("FAILOVER_ENABLED") != "false";
    public int MaxAttempts => int.TryParse(Get("MAX_ATTEMPTS"), out var n) ? Math.Clamp(n, 1, 10) : 3;
    public bool QueueWorker => Get("QUEUE_WORKER") == "true";
    public string? QueueTriggerKey => Get("QUEUE_TRIGGER_KEY");
    public string? CountryCode => IsSms ? Get("DEFAULT_COUNTRY_CODE") : null;

    /// <summary>A database value picks an account from the list. It can never name an environment variable.</summary>
    public ProviderAccount? Find(string? account, string providerType) => Accounts.FirstOrDefault(a =>
        a.Name.Equals(account?.Trim(), StringComparison.OrdinalIgnoreCase)
        && a.ProviderType.Equals(providerType.Replace("_", ""), StringComparison.OrdinalIgnoreCase));

    private string? Get(string key)
    {
        var field = Manifest.Settings.FirstOrDefault(f => f.Key == key) ?? throw new InvalidOperationException($"Undeclared setting {key}.");
        return source.Get($"{Manifest.Prefix}_{key}") ?? field.Default;
    }
}
