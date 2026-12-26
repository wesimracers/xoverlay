using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Wsr.Engineer.Tests;

public sealed class ChatStaysOutTests
{
    /// <summary>Whoever writes into the chat must not be able to speak to the engineer. The simplest proof: his code does not even know the chat.</summary>
    [Fact]
    public void The_engineer_does_not_know_the_chat()
    {
        using var file = new PEReader(File.OpenRead(typeof(Facts.FactSheet).Assembly.Location));
        var reader = file.GetMetadataReader();
        var used = reader.TypeReferences.Select(reader.GetTypeReference).Select(type => $"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}").ToList();
        Assert.Contains(used, name => name.StartsWith("Wsr.Core.", StringComparison.Ordinal));
        Assert.DoesNotContain(used, name => name.StartsWith("Wsr.Core.Chat.", StringComparison.Ordinal) || name is "Wsr.Core.Overlays.ChatPanel" or "Wsr.Core.Overlays.ChatLine");
    }
}
