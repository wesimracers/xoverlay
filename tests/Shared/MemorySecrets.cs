using System.Collections.Concurrent;
using Wsr.Core.Util;

namespace Wsr.Tests;

internal sealed class MemorySecrets : ISecretStore
{
    public ConcurrentDictionary<string, string> All { get; } = new();
    public Action<string>? BeforeWrite { get; set; }
    public Action<string>? BeforeRead { get; set; }

    public bool Has(string name) => All.ContainsKey(name);

    public string? Read(string name)
    {
        BeforeRead?.Invoke(name);
        return All.GetValueOrDefault(name);
    }

    public void Write(string name, string? value)
    {
        BeforeWrite?.Invoke(name);
        if (value is null) All.TryRemove(name, out _);
        else All[name] = value;
    }
}
