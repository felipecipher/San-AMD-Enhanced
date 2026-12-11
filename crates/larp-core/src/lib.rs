//! Shared plumbing for every larp crate and tool.
//!
//! * [`config`]: where the user's files live (never inside the repository).
//! * [`policy`]: the runtime half of rule #1, refusing to write
//!   game-derived data into the source tree.
//! * [`logging`]: one tracing setup for all binaries.

pub mod config;
pub mod i18n;
pub mod logging;
pub mod pad;
pub mod policy;
pub mod runinfo;

pub use config::Config;
pub use policy::{PolicyError, ensure_outside_repo};

/// Native display output `(width, height)` requested at startup for non-16:9 / ultrawide modes.
pub static NATIVE_OUTPUT: std::sync::OnceLock<(u32, u32)> = std::sync::OnceLock::new();
