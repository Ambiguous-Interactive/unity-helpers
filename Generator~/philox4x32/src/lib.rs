// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
// Philox4x32-10, adapted from Random123 (BSD-3-Clause). Reference pin:
// https://github.com/DEShawResearch/random123/blob/9545ff6413f258be2f04c1d319d99aaef7521150/include/Random123/philox.h
/*
Copyright 2010-2011, D. E. Shaw Research.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

* Redistributions of source code must retain the above copyright
  notice, this list of conditions, and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright
  notice, this list of conditions, and the following disclaimer in the
  documentation and/or other materials provided with the distribution.

* Neither the name of D. E. Shaw Research nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
*/

//! Philox4x32-10 raw draws for deterministic gameplay and simulation.
//!
//! ```
//! use unity_helpers_philox::Philox4x32;
//!
//! let mut replay = Philox4x32::new(42, 7, 123);
//! assert_eq!(replay.next_u32(), Philox4x32::draw(42, 7, 123));
//! assert_eq!(replay.next_word_index(), 124);
//! ```

#![no_std]
#![forbid(unsafe_code)]

/// A cursor over one Unity Helpers Philox4x32 stream.
#[derive(Clone, Debug)]
pub struct Philox4x32 {
    key: u64,
    stream: u64,
    index: u64,
    block: [u32; 4],
}

impl Philox4x32 {
    /// Starts at a 32-bit word index. Zero is valid for all three arguments.
    pub fn new(key: u64, stream: u64, index: u64) -> Self {
        let block = if index & 3 == 0 {
            [0; 4]
        } else {
            Self::draw_block(key, stream, index / 4)
        };
        Self {
            key,
            stream,
            index,
            block,
        }
    }

    /// Starts at word zero using the bytes returned by C# `Guid.ToByteArray()`.
    pub fn from_guid_bytes(bytes: [u8; 16]) -> Self {
        let seed = u128::from_le_bytes(bytes);
        Self::new(seed as u64, (seed >> 64) as u64, 0)
    }

    /// Returns a word at its address without advancing a cursor.
    pub fn draw(key: u64, stream: u64, index: u64) -> u32 {
        Self::draw_block(key, stream, index / 4)[(index % 4) as usize]
    }

    /// Returns four words in Random123 order for a full 64-bit block index.
    pub fn draw_block(key: u64, stream: u64, block_index: u64) -> [u32; 4] {
        let mut key_low = key as u32;
        let mut key_high = (key >> 32) as u32;
        let mut words = [
            block_index as u32,
            (block_index >> 32) as u32,
            stream as u32,
            (stream >> 32) as u32,
        ];
        for _ in 0..10 {
            let product0 = 0xd251_1f53 * u64::from(words[0]);
            let product1 = 0xcd9e_8d57 * u64::from(words[2]);
            words = [
                (product1 >> 32) as u32 ^ words[1] ^ key_low,
                product1 as u32,
                (product0 >> 32) as u32 ^ words[3] ^ key_high,
                product0 as u32,
            ];
            key_low = key_low.wrapping_add(0x9e37_79b9);
            key_high = key_high.wrapping_add(0xbb67_ae85);
        }
        words
    }

    /// Returns the index to use with the same key and stream to resume raw draws.
    pub fn next_word_index(&self) -> u64 {
        self.index
    }

    /// Consumes one word and wraps to index zero within the same stream.
    pub fn next_u32(&mut self) -> u32 {
        let lane = (self.index % 4) as usize;
        if lane == 0 {
            self.block = Self::draw_block(self.key, self.stream, self.index / 4);
        }
        self.index = self.index.wrapping_add(1);
        self.block[lane]
    }

    /// Consumes two consecutive words with the first in the upper half.
    pub fn next_u64(&mut self) -> u64 {
        let upper = u64::from(self.next_u32());
        let lower = u64::from(self.next_u32());
        (upper << 32) | lower
    }
}
