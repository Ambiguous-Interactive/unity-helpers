// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

use std::path::Path;
use std::process::Command;
use unity_helpers_philox::Philox4x32;

const GUID: &str = "00010203-0405-0607-0809-0a0b0c0d0e0f";
const KEY: u64 = 0x0607_0405_0001_0203;
const STREAM: u64 = 0x0f0e_0d0c_0b0a_0908;

#[test]
fn random123_ten_round_vectors() {
    // https://github.com/DEShawResearch/random123/blob/9545ff6413f258be2f04c1d319d99aaef7521150/tests/kat_vectors
    for (key, stream, block, expected) in [
        (0, 0, 0, [0x6627e8d5, 0xe169c58d, 0xbc57ac4c, 0x9b00dbd8]),
        (
            u64::MAX,
            u64::MAX,
            u64::MAX,
            [0x408f276d, 0x41c83b0e, 0xa20bc7c6, 0x6d5451fd],
        ),
        (
            0x299f31d0a4093822,
            0x0370734413198a2e,
            0x85a308d3243f6a88,
            [0xd16cfe09, 0x94fdcceb, 0x5001e420, 0x24126ea1],
        ),
    ] {
        assert_eq!(Philox4x32::draw_block(key, stream, block), expected);
    }
}

#[test]
fn guid_bytes_and_every_lane_match_the_reference() {
    // Guid.ToByteArray() for GUID and two blocks from the pinned Random123 C++ generator.
    let mut seeded =
        Philox4x32::from_guid_bytes([3, 2, 1, 0, 5, 4, 7, 6, 8, 9, 10, 11, 12, 13, 14, 15]);
    let expected = [
        0xd6dd40da, 0xa02cd7b3, 0x9f892824, 0x83f3ab4d, 0x561b3536, 0x226849cf, 0x2de3f8bd,
        0x58e331af,
    ];
    for (index, word) in (0..).zip(expected) {
        assert_eq!(seeded.next_word_index(), index);
        assert_eq!(seeded.next_u32(), word);
        assert_eq!(Philox4x32::draw(KEY, STREAM, index), word);
        assert_eq!(Philox4x32::new(KEY, STREAM, index).next_u32(), word);
    }
}

#[test]
fn mixed_draws_cross_block_and_word_index_boundaries() {
    for (index, wide) in [
        (0x3_ffff_ffff, 0x6cbc_2992_37d6_1bbe),
        (u64::MAX, 0x951e_df52_d6dd_40da),
    ] {
        let mut replay = Philox4x32::new(KEY, STREAM, index);
        assert_eq!(Philox4x32::draw(KEY, STREAM, index), (wide >> 32) as u32);
        assert_eq!(
            Philox4x32::draw(KEY, STREAM, index.wrapping_add(1)),
            wide as u32
        );
        assert_eq!(replay.next_u64(), wide);
        let next = index.wrapping_add(2);
        assert_eq!(replay.next_word_index(), next);
        assert_eq!(replay.next_u32(), Philox4x32::draw(KEY, STREAM, next));
    }
}

fn first_mismatch(raw: &[u8], mut replay: Philox4x32, width: usize) -> Option<usize> {
    match width {
        32 => raw
            .chunks(4)
            .position(|word| word != replay.next_u32().to_le_bytes()),
        64 => raw
            .chunks(8)
            .position(|word| word != replay.next_u64().to_le_bytes()),
        _ => panic!("unexpected width {width}"),
    }
}

#[test]
fn raw_bytes_match_the_managed_generator() {
    let project = Path::new("../WallstopStudios.UnityHelpers.RandomQuality");
    let build = Command::new("dotnet")
        .current_dir(project)
        .args(["build", "-c", "Release", "--nologo", "-v", "quiet"])
        .output()
        .expect("build the .NET RandomQuality host");
    assert!(
        build.status.success(),
        "{}{}",
        String::from_utf8_lossy(&build.stdout),
        String::from_utf8_lossy(&build.stderr)
    );
    let host = project.join("bin/Release/net9.0/WallstopStudios.UnityHelpers.RandomQuality.dll");
    const BYTES: usize = 1024 * 1024;
    for (seed, key, stream, starts) in [
        (
            GUID,
            KEY,
            STREAM,
            &[0, 1, 2, 3, 0x3_ffff_ffff, u64::MAX][..],
        ),
        (
            "12345678-1234-1234-1234-123456789012",
            0x1234_1234_1234_5678,
            0x1290_7856_3412_3412,
            &[0],
        ),
        ("00000000-0000-0000-0000-000000000000", 0, 0, &[0]),
        (
            "00000001-2345-8000-fe00-0001000000ff",
            0x8000_2345_0000_0001,
            0xff00_0000_0100_00fe,
            &[1 << 63, u64::MAX - 1],
        ),
    ] {
        for &index in starts {
            let replay = Philox4x32::new(key, stream, index);
            for width in [32, 64] {
                let mut command = Command::new("dotnet");
                command.arg(&host).args([
                    "--generator",
                    "Philox4x32",
                    "--seed",
                    seed,
                    "--width",
                    &width.to_string(),
                    "--bytes",
                    &BYTES.to_string(),
                ]);
                if index != 0 {
                    command.arg("--word-index").arg(index.to_string());
                }
                let out = command.output().expect("read managed Philox stream");
                assert!(
                    out.status.success(),
                    "{}",
                    String::from_utf8_lossy(&out.stderr)
                );
                let mut bytes = out.stdout;
                assert_eq!(bytes.len(), BYTES);
                assert_eq!(
                    first_mismatch(&bytes, replay.clone(), width),
                    None,
                    "{seed} at word {index}, width {width}"
                );
                bytes[width / 8] ^= 1;
                assert_eq!(first_mismatch(&bytes, replay.clone(), width), Some(1));
            }
        }
    }
}
