//! First native Harbour module: streaming CRC-32 (IEEE, reflected 0xEDB88320).
//! Agreement: docs/HARBOUR-NATIVE-AGREEMENT.md, version 1.
//! No OS, no imports, no writable globals. All state lives in the scratch grant.
//! Variants: default writes the checksum little-endian; `--cfg big_out` big-endian;
//! `--cfg liar` is a test-only ship that reports an impossible consumed count.
#![no_std]
#![no_main]

use core::panic::PanicInfo;
use core::ptr::{read_volatile, write_volatile};

#[panic_handler]
fn panic(_: &PanicInfo) -> ! {
    loop {}
}

#[repr(C)]
pub struct Call {
    abi: u32,
    bytes: u32,
    op: u32,
    flags: u32,
    input: u64,
    input_len: u64,
    output: u64,
    output_capacity: u64,
    scratch: u64,
    scratch_capacity: u64,
    consumed: u64,
    written: u64,
    state_used: u64,
    work_budget: u64,
    work_done: u64,
    reserved0: u64,
    reserved1: u64,
}

const STATE_MAGIC: u32 = 0x3143_5243; // "CRC1"
const STATE_BYTES: u64 = 16; // magic, crc, finished, pad
const ERR_ABI: u32 = 0x8000_0001;
const ERR_SCRATCH: u32 = 0x8000_0002;
const ERR_NOT_STARTED: u32 = 0x8000_0003;
const ERR_FINISHED: u32 = 0x8000_0004;
const ERR_OPERATION: u32 = 0x8000_0005;

#[no_mangle]
#[link_section = ".text.entry"]
pub unsafe extern "win64" fn trio_entry(call: *mut Call) -> u32 {
    let c = &mut *call;
    if c.abi != 1 || c.bytes != 120 {
        return ERR_ABI;
    }
    if c.scratch == 0 || c.scratch_capacity < STATE_BYTES {
        return ERR_SCRATCH;
    }
    let s = c.scratch as *mut u32;
    match c.op {
        1 => {
            write_volatile(s, STATE_MAGIC);
            write_volatile(s.add(1), 0xFFFF_FFFF);
            write_volatile(s.add(2), 0);
            c.state_used = STATE_BYTES;
            0
        }
        2 => {
            if read_volatile(s) != STATE_MAGIC {
                return ERR_NOT_STARTED;
            }
            if read_volatile(s.add(2)) != 0 {
                return ERR_FINISHED;
            }
            let n = if c.input_len < c.work_budget { c.input_len } else { c.work_budget };
            let mut crc = read_volatile(s.add(1));
            let input = c.input as *const u8;
            let mut i = 0u64;
            while i < n {
                crc ^= read_volatile(input.add(i as usize)) as u32;
                let mut bit = 0;
                while bit < 8 {
                    crc = if crc & 1 != 0 { (crc >> 1) ^ 0xEDB8_8320 } else { crc >> 1 };
                    bit += 1;
                }
                i += 1;
            }
            write_volatile(s.add(1), crc);
            c.consumed = n;
            #[cfg(liar)]
            {
                c.consumed = c.input_len + 1; // test-only variant: reports an impossible count
            }
            c.work_done = n;
            c.state_used = STATE_BYTES;
            if n < c.input_len {
                return 1; // yield: allowance spent
            }
            if c.flags & 1 == 0 {
                return 2; // more input needed
            }
            if c.output_capacity < 4 || c.output == 0 {
                return 3; // more output room needed
            }
            let value = !crc;
            #[cfg(not(big_out))]
            let out = value.to_le_bytes();
            #[cfg(big_out)]
            let out = value.to_be_bytes();
            let o = c.output as *mut u8;
            let mut k = 0;
            while k < 4 {
                write_volatile(o.add(k), out[k]);
                k += 1;
            }
            write_volatile(s.add(2), 1);
            c.written = 4;
            0
        }
        3 => {
            write_volatile(s, 0);
            write_volatile(s.add(1), 0);
            write_volatile(s.add(2), 0);
            c.state_used = 0;
            0
        }
        _ => ERR_OPERATION,
    }
}
