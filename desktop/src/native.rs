//! Ships on the desktop: not run on this host yet. Every request is refused by name before
//! any code is entered, and nothing is ever held.

use crate::ship::Grant;

pub fn held() -> u64 {
    0
}

pub struct Outcome {
    pub written: usize,
    pub calls: u32,
    pub yields: u32,
}

pub fn run(_package: &[u8], _kept: &[u8; 32], _grant: Grant, _size: u32, _chunk: usize, _budget: u64, _output_cap: usize, _byte: impl Fn(u32) -> u8, _sink: &mut [u8]) -> Result<Outcome, &'static str> {
    Err("this desktop host runs no ships yet")
}
