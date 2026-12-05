namespace Pages.Proxy;

/// <summary>What a page sees of the proxy settings: never the key, only that there is one and its visible id.</summary>
public sealed record ProxySettingsDto(string? Url, bool Enabled, bool KeySet, string? KeyId, string? Trouble, DateTimeOffset? LastGood);
public sealed record ProxySettingsRequest(string? Url, bool? Enabled);
public sealed record ProxyKeyRequest(string? Key);
public sealed record ProxyTestDto(string Label, string Mode, string[] Domains, string[] Patterns, bool AnyName, int Max, int Used, int NewNamesPerDay, bool Enabled);
