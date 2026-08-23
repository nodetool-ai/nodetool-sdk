using Nodetool.SDK.Utilities.Execution;
using VL.Core;

namespace Nodetool.SDK.VL.Utilities;

internal static class VlInputSignature
{
    internal static ulong Compute(IReadOnlyDictionary<string, IVLPin> inputPins)
    {
        var hash = InputValueHasher.InitialHash;
        foreach (var input in inputPins)
        {
            if (IsExecutionControl(input.Key))
                continue;

            hash = InputValueHasher.AddString(hash, input.Key);
            hash = InputValueHasher.AddValue(hash, input.Value.Value);
        }
        return hash;
    }

    private static bool IsExecutionControl(string name)
        => name is "Run" or "Cancel" or "AutoRun" or
            "RestartOnChange" or "ExecutionTimeoutSeconds";
}
