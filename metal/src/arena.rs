//! arena — where native ships run on metal: one static block in Mother's own image (.bss).
//! link.ld asserts the image ends below the stack, so this is real RAM that overlaps
//! nothing else of hers. Metal has no NX bit, so the block is executable as it stands.

use core::ptr::addr_of_mut;

#[repr(C, align(4096))]
struct Arena([u8; crate::native::ARENA_BYTES]);
static mut ARENA: Arena = Arena([0; crate::native::ARENA_BYTES]);

pub fn base() -> *mut u8 {
    // SAFETY: only forms a pointer to the static arena.
    unsafe { addr_of_mut!(ARENA) as *mut u8 }
}

/// On bare metal memory is identity-mapped with no NX bit yet, so code protection
/// transitions are a no-op here; `desktop/src/arena.rs` enforces real W^X transitions.
pub fn protect_code(_exec: bool) -> Result<(), &'static str> {
    Ok(())
}
