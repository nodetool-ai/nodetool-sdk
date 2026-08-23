using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Nodetool.SDK.Utilities.Execution;

/// <summary>
/// Computes a process-local signature for a set of inputs.
/// Useful for "execute on change" style scheduling in UI hosts (VL/WPF/etc.).
/// </summary>
public static class InputSignature
{
    public static string Compute(
        IReadOnlyDictionary<string, object?> inputs,
        IEnumerable<string>? excludeKeys = null)
    {
        if (inputs == null) throw new ArgumentNullException(nameof(inputs));

        var exclude = excludeKeys != null
            ? new HashSet<string>(excludeKeys, StringComparer.Ordinal)
            : null;

        var hash = InputValueHasher.InitialHash;
        foreach (var kvp in inputs.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (exclude != null && exclude.Contains(kvp.Key))
                continue;

            hash = InputValueHasher.AddString(hash, kvp.Key);
            hash = InputValueHasher.AddValue(hash, kvp.Value);
        }
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    public static string ValueFragment(object? value)
        => InputValueHasher.AddValue(InputValueHasher.InitialHash, value)
            .ToString("x16", CultureInfo.InvariantCulture);
}


