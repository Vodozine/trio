//! arena — where native ships run on the desktop. Metal keeps its arena in Mother's own
//! image; an operating system enforces W^X, so here the arena is allocated read+write once
//! (`VirtualAlloc` on Windows, `mmap` on Linux) and ONLY the page-aligned `CODE` region
//! switches to read+execute (`VirtualProtect` / `mprotect`) while a ship is loaded.
//!
//! Honest boundary, as on metal: a trusted, cooperative proof. The ship runs in this
//! process on Mother's thread with this process's rights, but no RWX page ever exists:
//! code is never writable while executable, and scratch/input/output/record are never
//! executable.

use std::sync::OnceLock;

static BASE: OnceLock<usize> = OnceLock::new();

#[cfg(windows)]
fn ask() -> *mut u8 {
    extern "system" {
        fn VirtualAlloc(addr: *mut u8, size: usize, kind: u32, protect: u32) -> *mut u8;
    }
    const MEM_COMMIT_RESERVE: u32 = 0x3000;
    const PAGE_READWRITE: u32 = 0x04;
    // SAFETY: a fresh anonymous RW block; no existing memory is touched.
    unsafe { VirtualAlloc(core::ptr::null_mut(), crate::native::ARENA_BYTES, MEM_COMMIT_RESERVE, PAGE_READWRITE) }
}

#[cfg(unix)]
fn ask() -> *mut u8 {
    extern "C" {
        fn mmap(addr: *mut u8, len: usize, prot: i32, flags: i32, fd: i32, off: i64) -> *mut u8;
    }
    const PROT_RW: i32 = 1 | 2;
    const MAP_PRIVATE_ANONYMOUS: i32 = 0x02 | 0x20;
    // SAFETY: a fresh anonymous RW mapping; no existing memory is touched.
    let p = unsafe { mmap(core::ptr::null_mut(), crate::native::ARENA_BYTES, PROT_RW, MAP_PRIVATE_ANONYMOUS, -1, 0) };
    if p as isize == -1 { core::ptr::null_mut() } else { p }
}

pub fn base() -> *mut u8 {
    let b = *BASE.get_or_init(|| {
        let p = ask();
        if p.is_null() {
            crate::hands::send("desktop: the operating system gave no memory for ships\r\n");
            std::process::exit(3);
        }
        p as usize
    });
    b as *mut u8
}

/// Toggle W^X on the page-aligned `CODE` grant (`0..CODE_BYTES`):
/// `exec = true` -> RX (`PAGE_EXECUTE_READ` / `PROT_READ|PROT_EXEC`),
/// `exec = false` -> RW (`PAGE_READWRITE` / `PROT_READ|PROT_WRITE`).
#[cfg(windows)]
pub fn protect_code(exec: bool) -> Result<(), &'static str> {
    extern "system" {
        fn VirtualProtect(addr: *mut u8, size: usize, new_protect: u32, old_protect: *mut u32) -> i32;
    }
    const PAGE_READWRITE: u32 = 0x04;
    const PAGE_EXECUTE_READ: u32 = 0x20;
    let prot = if exec { PAGE_EXECUTE_READ } else { PAGE_READWRITE };
    let mut old: u32 = 0;
    // SAFETY: `base()` is page-aligned and `CODE_BYTES` (64 KB) is a multiple of 4096 inside the arena.
    let ok = unsafe { VirtualProtect(base(), crate::native::CODE_BYTES, prot, &mut old) };
    if ok == 0 {
        Err("desktop: VirtualProtect failed on ship code grant")
    } else {
        Ok(())
    }
}

#[cfg(unix)]
pub fn protect_code(exec: bool) -> Result<(), &'static str> {
    extern "C" {
        fn mprotect(addr: *mut u8, len: usize, prot: i32) -> i32;
    }
    const PROT_RW: i32 = 1 | 2;
    const PROT_RX: i32 = 1 | 4;
    let prot = if exec { PROT_RX } else { PROT_RW };
    // SAFETY: `base()` is page-aligned and `CODE_BYTES` is a multiple of 4096 inside the arena.
    let rc = unsafe { mprotect(base(), crate::native::CODE_BYTES, prot) };
    if rc != 0 {
        Err("desktop: mprotect failed on ship code grant")
    } else {
        Ok(())
    }
}

/// A ship runs on Mother's stack, as on metal, and need not touch it page by page. Windows
/// commits a thread's stack one guard page at a time, so walk the first megabyte below
/// here once, in order, before any ship is entered.
#[inline(never)]
pub fn ready_stack() {
    let mut room = [0u8; 1024 * 1024];
    let mut i = room.len();
    while i >= 4096 {
        i -= 4096;
        // SAFETY: inside the local array.
        unsafe { core::ptr::write_volatile(room.as_mut_ptr().add(i), 1) };
    }
    core::hint::black_box(&room);
}
