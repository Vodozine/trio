//! arena — where native ships run on the desktop. Metal keeps its arena in Mother's own
//! image; an operating system does not execute ordinary memory, so here the arena is one
//! block asked of it once, readable, writable and executable (VirtualAlloc on Windows,
//! mmap on Linux). Metal's reviewed runner (metal/src/native.rs) does everything else.
//!
//! Honest boundary, as on metal: a trusted, cooperative proof. The ship runs in this
//! process on Mother's thread, with this process's rights; the block is writable and
//! executable at once, and nothing but the agreement keeps a ship inside its grants.

use std::sync::OnceLock;

static BASE: OnceLock<usize> = OnceLock::new();

#[cfg(windows)]
fn ask() -> *mut u8 {
    extern "system" {
        fn VirtualAlloc(addr: *mut u8, size: usize, kind: u32, protect: u32) -> *mut u8;
    }
    const MEM_COMMIT_RESERVE: u32 = 0x3000;
    const PAGE_EXECUTE_READWRITE: u32 = 0x40;
    // SAFETY: a fresh anonymous block; no existing memory is touched.
    unsafe { VirtualAlloc(core::ptr::null_mut(), crate::native::ARENA_BYTES, MEM_COMMIT_RESERVE, PAGE_EXECUTE_READWRITE) }
}

#[cfg(unix)]
fn ask() -> *mut u8 {
    extern "C" {
        fn mmap(addr: *mut u8, len: usize, prot: i32, flags: i32, fd: i32, off: i64) -> *mut u8;
    }
    const PROT_RWX: i32 = 1 | 2 | 4;
    const MAP_PRIVATE_ANONYMOUS: i32 = 0x02 | 0x20;
    // SAFETY: a fresh anonymous mapping; no existing memory is touched.
    let p = unsafe { mmap(core::ptr::null_mut(), crate::native::ARENA_BYTES, PROT_RWX, MAP_PRIVATE_ANONYMOUS, -1, 0) };
    if p as isize == -1 { core::ptr::null_mut() } else { p }
}

pub fn base() -> *mut u8 {
    let b = *BASE.get_or_init(|| {
        let p = ask();
        if p.is_null() {
            crate::hands::send("desktop: the operating system gave no executable memory for ships\r\n");
            std::process::exit(3);
        }
        p as usize
    });
    b as *mut u8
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
