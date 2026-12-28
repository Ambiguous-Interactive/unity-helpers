# Bundled .NET assemblies

The BCL and Immutable DLLs come from official NuGet 10.0.16 packages,
source commit `70751fcf866e05a69b085a8d9e233b5da81aef80`.
Use `lib/netstandard2.1` for Microsoft.Bcl.AsyncInterfaces. It forwards the async
types to .NET Standard 2.1 so consumers and the bundled JSON writer use the same
`IAsyncDisposable`. Use `lib/netstandard2.0` for the other three BCL assemblies and Immutable.
Unsafe remains at 6.1.2. Existing plugin importers and GUIDs are preserved.
The four BCL XML files retain the official package content with byte order marks and trailing whitespace removed.

| DLL                                        | Package version | DLL SHA256                                                         |
| ------------------------------------------ | --------------- | ------------------------------------------------------------------ |
| Microsoft.Bcl.AsyncInterfaces.dll          | 10.0.16         | `6e94e2df42383aa440637d74cbe76dd607178f3663ffc1ea22a1a2e7d2171a75` |
| System.IO.Pipelines.dll                    | 10.0.16         | `103598b3f0fc92a78ae6cf7a876ff9ce00b787222d2312f4c25ad1324796736c` |
| System.Text.Encodings.Web.dll              | 10.0.16         | `91d9cafceded3c65d998819105a6b46ca6696ad665cfa54ce7db901950687568` |
| System.Text.Json.dll                       | 10.0.16         | `0d3a72bdda8b205b8d304607f893f610ee38e283930a05139ed2c3d5a799407b` |
| System.Collections.Immutable.dll           | 10.0.16         | `e4eff22995a6adae689b4a53303290634a6c7113b9437f4a20a4858af397f292` |
| System.Runtime.CompilerServices.Unsafe.dll | 6.1.2           | `fd67abc4c4af10affbcd42fd68a2a7bc361b26714afe6965d4d0d139459d8297` |

## Package provenance

| NuGet package                                                                                                               | Package SHA256                                                     |
| --------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------ |
| [microsoft.bcl.asyncinterfaces 10.0.16](https://www.nuget.org/packages/microsoft.bcl.asyncinterfaces/10.0.16)               | `bde6e975da89d97dbaa3d049219b63c2f64c5625ab91fb20f3dfaf9bcff75ff8` |
| [system.io.pipelines 10.0.16](https://www.nuget.org/packages/system.io.pipelines/10.0.16)                                   | `8dde2b09afda3d8f30f1dd5057109e9137f2cf575639d9c968ee3391a78237b3` |
| [system.text.encodings.web 10.0.16](https://www.nuget.org/packages/system.text.encodings.web/10.0.16)                       | `fe42ab593dd56a97ccca21b9d9cf7d372387ffcab1eb790222d83ca95f62a553` |
| [system.text.json 10.0.16](https://www.nuget.org/packages/system.text.json/10.0.16)                                         | `017dfc648fb2acd4d3d0e9e650a43725fdbedf2cd3cef9ce07da4246a9eee5ed` |
| [system.collections.immutable 10.0.16](https://www.nuget.org/packages/system.collections.immutable/10.0.16)                 | `5c03b74fd1abbb3c7b2e053718225bb83d887823808dc8c6a7800a3d43675410` |
| [system.runtime.compilerservices.unsafe 6.1.2](https://www.nuget.org/packages/system.runtime.compilerservices.unsafe/6.1.2) | `5f6a7f53af3465f92beb6da873ebe0e496206c313313b98badee4355a6b25937` |

Download packages from NuGet's v3 flat container, verify their package hashes, then
extract the assets for the targets above. Keep the matching XML files and
preserve existing importers. Do not copy another Unsafe DLL into this directory.

For System.Text.Json 10.0.16, the .NET Standard dependency group names companion
BCL 10.0.16, Buffers 4.6.1, Memory 4.6.3, Unsafe 6.1.2 and Tasks.Extensions 4.6.3.
Unity supplies the framework assemblies; a NuGet version alone does not establish
the actual loaded framework identity. Check the binder and supported editor/player
profiles when refreshing these assets. See the
[assembly ownership guide](../../docs/guides/bundled-assembly-conflicts.md).
