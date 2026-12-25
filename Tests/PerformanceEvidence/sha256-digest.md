# SHA-256 of byte spans

`Objects.TrySha256` and `Objects.Sha256Hex(ReadOnlySpan<byte>)` use the package's own SHA-256. The
rounds now read the message schedule and the round constants from the fields of a 16-word block
instead of from spans, and they no longer move eight variables in every round. The digests are the same.

The table shows the median time of one call in microseconds. The runtime is the Mono of Unity
2021.3.45f1 (Mono 6.13.0, Linux x64), hosted outside the editor. Before,
after and platform ran in turn, and the order was reversed in every second round. The platform column
is one reused `SHA256` instance (`SHA256Managed`) with `TryComputeHash`.

| Bytes     |    Before |    After |  Platform | After / platform (quartiles) |
| --------- | --------: | -------: | --------: | ---------------------------: |
| 0         |     0.653 |    0.313 |     0.446 |                    0.66–0.73 |
| 32        |     0.651 |    0.312 |     0.459 |                    0.65–0.70 |
| 64        |     1.177 |    0.534 |     0.753 |                    0.68–0.73 |
| 1,024     |     9.069 |    3.624 |     5.445 |                    0.62–0.69 |
| 65,536    |   534.000 |  205.750 |   322.350 |                    0.59–0.67 |
| 532,480   |  4354.900 | 1680.900 |  2587.800 |                    0.62–0.66 |
| 2,510,848 | 21189.700 | 8278.500 | 15002.500 |                    0.53–0.60 |

On .NET 9.0.22, 2,510,848 bytes took 7487.395 before, 5518.129 after and 693.248 with the platform
provider. There, the hash allocated no managed memory at 0, 65, 65,536 and 2,510,848 bytes.

These numbers do not cover IL2CPP, WebGL, other processors or other Unity versions.
`Sha256TimingTests` logs the package and platform times and, on Mono, fails if the package takes more
than 1.25 times as long. An editor with Debug code optimization needs about the same time for both.
