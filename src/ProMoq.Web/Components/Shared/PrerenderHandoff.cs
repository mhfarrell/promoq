using System.Text.Json;
using Microsoft.AspNetCore.Components;

namespace ProMoq.Web.Components.Shared;

/// <summary>
/// Hands a page's prerendered data to its interactive circuit, so the page doesn't load twice.
/// The browser sends persisted state back over SignalR when the circuit starts, and that message is capped
/// (32 KB by default; the encoded state is roughly 1.8 times the JSON). A value over <see cref="MaxBytes"/> is not
/// handed over: that page loads again on the circuit, which is slower but safe.
/// </summary>
public static class PrerenderHandoff
{
    /// <summary>Largest value, in UTF-8 JSON bytes, that is handed over.</summary>
    /// <remarks>
    /// Measured: the encoded state is about 1.79 times the JSON plus about 1.3 KB of the framework's own state, so
    /// 12 KB encodes to about 23 KB, leaving room for the rest of the circuit-start message.
    /// </remarks>
    public const int MaxBytes = 12 * 1024;

    /// <summary>Persists <paramref name="value"/> under <paramref name="key"/> when it fits; returns whether it did.</summary>
    public static bool TryPersist<T>(PersistentComponentState state, string key, T value)
    {
        // Count serialised bytes, not characters: escaped non-ASCII text grows several-fold.
        if (JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length > MaxBytes)
        {
            return false;
        }

        state.PersistAsJson(key, value);
        return true;
    }
}
