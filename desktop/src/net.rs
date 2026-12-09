//! The desktop's border: what metal's net.rs offers Mother, carried by the operating system.
//! One exchange per crossing: connect, send the request, read until the far side closes
//! (or the room is full). An https crossing is TLS by rustls with the Mozilla roots; if TLS
//! cannot be held the border closes and nothing is read in the clear.

use core::fmt;
use std::io::{Read, Write};
use std::net::{SocketAddr, TcpStream, ToSocketAddrs};
use std::sync::Arc;
use std::time::{Duration, Instant};

pub use smoltcp::wire::{Ipv4Address, Ipv4Cidr};

const CONNECT: Duration = Duration::from_secs(10);
const QUIET: Duration = Duration::from_secs(120); // a model may think for a while before it answers

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Lease {
    Asking,
    Held { address: Ipv4Cidr, router: Option<Ipv4Address>, dns: Option<Ipv4Address> },
    Unanswered,
}

impl fmt::Display for Lease {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        match *self {
            Lease::Asking => write!(f, "asking the operating system for its network"),
            Lease::Unanswered => write!(f, "border closed [no-lease]: the operating system offers no network"),
            Lease::Held { .. } => write!(f, "the operating system's network (its own addresses and names)"),
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Closed {
    NoLease,
    DnsFailed,
    Unreachable,
    Timeout,
    /// The TLS crossing could not be held; nothing was read in the clear.
    Tls(&'static str),
}

impl Closed {
    pub fn tag(self) -> &'static str {
        match self {
            Closed::NoLease => "no-lease",
            Closed::DnsFailed => "dns-failed",
            Closed::Unreachable => "unreachable",
            Closed::Timeout => "timeout",
            Closed::Tls(_) => "tls-failed",
        }
    }
    pub fn why(self) -> &'static str {
        match self {
            Closed::NoLease => "this machine offers no network",
            Closed::DnsFailed => "the host could not be resolved",
            Closed::Unreachable => "the host refused or never answered the connection",
            Closed::Timeout => "the remote went quiet before the document was complete",
            Closed::Tls(why) => why,
        }
    }
}

pub struct Got {
    pub len: usize,
    /// The reply ran past the buffer: what is here is the first part only.
    pub cut: bool,
    pub ms: u64,
    pub addr: Ipv4Address,
    pub tls12: bool,
}

pub struct Mac(pub [u8; 6]);

impl fmt::Display for Mac {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        let m = self.0;
        write!(f, "{:02x}:{:02x}:{:02x}:{:02x}:{:02x}:{:02x}", m[0], m[1], m[2], m[3], m[4], m[5])
    }
}

/// Kept for the shape metal's callers know; the operating system keeps the real buffers.
pub struct Store;
impl Store {
    pub fn new() -> Self {
        Store
    }
}

pub struct Net<'s> {
    pub lease: Lease,
    told: bool,
    tls: Arc<rustls::ClientConfig>,
    _store: core::marker::PhantomData<&'s mut Store>,
}

impl<'s> Net<'s> {
    pub fn new() -> Self {
        let mut roots = rustls::RootCertStore::empty();
        roots.extend(webpki_roots::TLS_SERVER_ROOTS.iter().cloned());
        let tls = rustls::ClientConfig::builder_with_provider(Arc::new(rustls::crypto::ring::default_provider()))
            .with_safe_default_protocol_versions()
            .expect("TLS 1.2 and 1.3")
            .with_root_certificates(roots)
            .with_no_client_auth();
        Net {
            lease: Lease::Held { address: Ipv4Cidr::new(Ipv4Address::new(0, 0, 0, 0), 0), router: None, dns: None },
            told: false,
            tls: Arc::new(tls),
            _store: core::marker::PhantomData,
        }
    }

    pub fn mac(&self) -> [u8; 6] {
        [0; 6]
    }

    /// The first turn tells Mother the network is there; after that nothing changes.
    pub fn poll(&mut self) -> Option<Lease> {
        if self.told {
            None
        } else {
            self.told = true;
            Some(self.lease)
        }
    }

    pub fn fetch(&mut self, host: &str, port: u16, request: &[u8], out: &mut [u8]) -> Result<Got, Closed> {
        self.cross(host, port, false, request, out)
    }

    pub fn cross(&mut self, host: &str, port: u16, tls: bool, request: &[u8], out: &mut [u8]) -> Result<Got, Closed> {
        let start = Instant::now();
        let addrs: Vec<SocketAddr> = (host, port).to_socket_addrs().map_err(|_| Closed::DnsFailed)?.collect();
        let Some(first) = addrs.iter().find(|a| a.is_ipv4()).or(addrs.first()).copied() else { return Err(Closed::DnsFailed) };
        let stream = TcpStream::connect_timeout(&first, CONNECT).map_err(|_| Closed::Unreachable)?;
        let _ = stream.set_read_timeout(Some(QUIET));
        let _ = stream.set_write_timeout(Some(CONNECT));
        let addr = match first {
            SocketAddr::V4(a) => {
                let o = a.ip().octets();
                Ipv4Address::new(o[0], o[1], o[2], o[3])
            }
            SocketAddr::V6(_) => Ipv4Address::new(0, 0, 0, 0),
        };
        let (len, cut) = if tls {
            let name = rustls::pki_types::ServerName::try_from(host.to_string()).map_err(|_| Closed::Tls("the host's name cannot carry TLS"))?;
            let conn = rustls::ClientConnection::new(self.tls.clone(), name).map_err(|_| Closed::Tls("TLS could not begin"))?;
            let mut s = rustls::StreamOwned::new(conn, stream);
            s.write_all(request).map_err(|e| tls_fault(e))?;
            read_all(&mut s, out).map_err(|e| tls_fault(e))?
        } else {
            let mut s = stream;
            s.write_all(request).map_err(|_| Closed::Unreachable)?;
            read_all(&mut s, out).map_err(|e| if e.kind() == std::io::ErrorKind::TimedOut || e.kind() == std::io::ErrorKind::WouldBlock { Closed::Timeout } else { Closed::Unreachable })?
        };
        Ok(Got { len, cut, ms: start.elapsed().as_millis() as u64, addr, tls12: false })
    }
}

fn tls_fault(e: std::io::Error) -> Closed {
    match e.kind() {
        std::io::ErrorKind::TimedOut | std::io::ErrorKind::WouldBlock => Closed::Timeout,
        std::io::ErrorKind::InvalidData => Closed::Tls("the host's certificate or TLS answer could not be trusted"),
        _ => Closed::Tls("the TLS crossing broke off"),
    }
}

/// Reads until the far side closes or `out` is full. A clean close without TLS close_notify
/// is taken as the end, as servers often do with Connection: close.
fn read_all(r: &mut impl Read, out: &mut [u8]) -> std::io::Result<(usize, bool)> {
    let mut n = 0;
    loop {
        if n == out.len() {
            let mut one = [0u8; 1];
            return Ok((n, matches!(r.read(&mut one), Ok(k) if k > 0)));
        }
        match r.read(&mut out[n..]) {
            Ok(0) => return Ok((n, false)),
            Ok(k) => n += k,
            Err(e) if e.kind() == std::io::ErrorKind::UnexpectedEof && n > 0 => return Ok((n, false)),
            Err(e) if e.kind() == std::io::ErrorKind::Interrupted => continue,
            Err(e) => return Err(e),
        }
    }
}
