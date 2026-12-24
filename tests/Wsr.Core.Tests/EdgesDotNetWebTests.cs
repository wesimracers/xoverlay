using Wsr.Core.Net;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The stand-in that tests and tools use must behave like the app's own web client, see EdgesWebTests.</summary>
public sealed class EdgesDotNetWebTests : WebContract
{
    protected override IWeb Make(TimeSpan livePatience) => new DotNetWeb { LivePatience = livePatience };
}
