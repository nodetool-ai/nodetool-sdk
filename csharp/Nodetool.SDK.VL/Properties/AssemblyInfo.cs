using System.Runtime.CompilerServices;
using VL.Core;
using VL.Core.CompilerServices;

[assembly: AssemblyInitializer(typeof(Nodetool.SDK.VL.Initialization))]
[assembly: InternalsVisibleTo("Nodetool.SDK.Tests")]
[assembly: InternalsVisibleTo("Nodetool.SDK.VL.UnitTests")]
[assembly: InternalsVisibleTo("Nodetool.SDK.VL.Tests")]
[assembly: InternalsVisibleTo("Nodetool.SDK.VL.HDE")]
