//! The cross hand: smoltcp over the e1000 wire. It asks the local link for a lease (DHCPv4),
//! answers ping, looks names up (DNS) and carries one HTTP exchange at a time over TCP,
//! in the clear for http:// and inside TLS 1.3 (tls.rs) for https://.
//! Pure safe `no_std` Rust: the card itself is in hands.rs, the HTTP words in http.rs.

use core::fmt;

use smoltcp::iface::{Config, Interface, SocketHandle, SocketSet, SocketStorage};
use smoltcp::phy::{Device, DeviceCapabilities, Medium, RxToken, TxToken};
use smoltcp::socket::{dhcpv4, dns, tcp};
use smoltcp::time::Instant;
use smoltcp::wire::{DnsQueryType, EthernetAddress, IpAddress, IpCidr, Ipv4Address, Ipv4Cidr};

use crate::hands::{self, Wire, FRAME};
use crate::tls::{self, TlsFault, TLS_RX, TLS_TX};

/// How long the local link gets to answer DHCP before the border says so.
pub const LEASE_WAIT_MS: u64 = 20_000;

struct Card {
    wire: Wire,
    rx: [u8; FRAME],
}

struct Rx<'a>(&'a [u8]);
struct Tx<'a>(&'a mut Wire);

impl RxToken for Rx<'_> {
    fn consume<R, F: FnOnce(&[u8]) -> R>(self, f: F) -> R {
        f(self.0)
    }
}

impl TxToken for Tx<'_> {
    fn consume<R, F: FnOnce(&mut [u8]) -> R>(self, len: usize, f: F) -> R {
        let mut f = Some(f);
        // The ring was checked free before this token was given out; if the card is still
        // busy, wait for it rather than lose the frame.
        loop {
            if let Some(r) = self.0.send(len, |buf| (f.take().unwrap())(buf)) {
                return r;
            }
            core::hint::spin_loop();
        }
    }
}

impl Device for Card {
    type RxToken<'a> = Rx<'a> where Self: 'a;
    type TxToken<'a> = Tx<'a> where Self: 'a;

    fn receive(&mut self, _: Instant) -> Option<(Rx<'_>, Tx<'_>)> {
        let len = self.wire.receive(&mut self.rx)?;
        Some((Rx(&self.rx[..len]), Tx(&mut self.wire)))
    }

    fn transmit(&mut self, _: Instant) -> Option<Tx<'_>> {
        if self.wire.can_send() { Some(Tx(&mut self.wire)) } else { None }
    }

    fn capabilities(&self) -> DeviceCapabilities {
        let mut caps = DeviceCapabilities::default();
        caps.medium = Medium::Ethernet;
        caps.max_transmission_unit = 1514;
        caps.max_burst_size = Some(1);
        caps
    }
}

/// What the local link has given this machine.
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Lease {
    Asking,
    Held { address: Ipv4Cidr, router: Option<Ipv4Address>, dns: Option<Ipv4Address> },
    Unanswered,
}

/// How long each part of a crossing may take before the border says so.
const DNS_WAIT_MS: u64 = 6_000;
const CONNECT_WAIT_MS: u64 = 8_000;
const QUIET_WAIT_MS: u64 = 45_000;

pub const TCP_RX: usize = 64 * 1024;
pub const TCP_TX: usize = 4 * 1024;

/// What the stack keeps: socket slots, one DNS query, and the TCP buffers. It lives in kmain
/// (there is no heap), and the network borrows it for good.
pub struct Store<'s> {
    sockets: [SocketStorage<'s>; 3],
    queries: [Option<dns::DnsQuery>; 1],
    rx: [u8; TCP_RX],
    tx: [u8; TCP_TX],
    tls_rx: [u8; TLS_RX],
    tls_tx: [u8; TLS_TX],
}

impl Store<'_> {
    pub fn new() -> Self {
        Store {
            sockets: [SocketStorage::EMPTY; 3],
            queries: [None],
            rx: [0; TCP_RX],
            tx: [0; TCP_TX],
            tls_rx: [0; TLS_RX],
            tls_tx: [0; TLS_TX],
        }
    }
}

/// Why a crossing did not complete, in the border's words.
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Closed {
    NoLease,
    DnsFailed,
    Unreachable,
    Timeout,
    /// The TLS 1.3 crossing could not be held; nothing was read in the clear.
    Tls(TlsFault),
}

impl Closed {
    pub fn tag(self) -> &'static str {
        match self {
            Closed::NoLease => "no-lease",
            Closed::DnsFailed => "dns-failed",
            Closed::Unreachable => "unreachable",
            Closed::Timeout => "timeout",
            Closed::Tls(f) => f.tag(),
        }
    }
    pub fn why(self) -> &'static str {
        match self {
            Closed::NoLease => "the local link has not given this machine an address",
            Closed::DnsFailed => "the host could not be resolved",
            Closed::Unreachable => "the host refused or never answered the connection",
            Closed::Timeout => "the remote went quiet before the document was complete",
            Closed::Tls(f) => f.why(),
        }
    }
}

/// What came back from one exchange.
pub struct Got {
    pub len: usize,
    /// The reply ran past the buffer: what is here is the first part only.
    pub cut: bool,
    pub ms: u64,
    pub addr: Ipv4Address,
    /// True when the crossing fell back from TLS 1.3 to TLS 1.2 (Stage 3c).
    pub tls12: bool,
}

/// The network, once the wire is up: one interface, DHCP, DNS and one TCP socket, polled.
pub struct Net<'s> {
    card: Card,
    iface: Interface,
    sockets: SocketSet<'s>,
    dhcp: SocketHandle,
    dns: SocketHandle,
    tcp: SocketHandle,
    started: u64,
    port: u16,
    tls_rx: &'s mut [u8],
    tls_tx: &'s mut [u8],
    pub lease: Lease,
}

pub fn now() -> Instant {
    Instant::from_millis(hands::millis() as i64)
}

impl<'s> Net<'s> {
    pub fn new(wire: Wire, store: &'s mut Store<'s>) -> Self {
        let mut card = Card { wire, rx: [0; FRAME] };
        let mut config = Config::new(EthernetAddress(card.wire.mac()).into());
        let seed = hands::seed();
        config.random_seed = seed;
        let iface = Interface::new(config, &mut card, now());
        let Store { sockets, queries, rx, tx, tls_rx, tls_tx } = store;
        let mut sockets = SocketSet::new(&mut sockets[..]);
        let dhcp = sockets.add(dhcpv4::Socket::new());
        let dns = sockets.add(dns::Socket::new(&[], &mut queries[..]));
        let tcp = sockets.add(tcp::Socket::new(tcp::SocketBuffer::new(&mut rx[..]), tcp::SocketBuffer::new(&mut tx[..])));
        let port = 49152 + (seed % 8192) as u16;
        Net {
            card,
            iface,
            sockets,
            dhcp,
            dns,
            tcp,
            started: hands::millis(),
            port,
            tls_rx: &mut tls_rx[..],
            tls_tx: &mut tls_tx[..],
            lease: Lease::Asking,
        }
    }

    /// Looks `host` up (a dotted address needs no lookup).
    fn resolve(&mut self, host: &str) -> Result<Ipv4Address, Closed> {
        if let Ok(a) = host.parse::<Ipv4Address>() {
            return Ok(a);
        }
        let server = match self.lease {
            Lease::Held { dns: Some(d), .. } => d,
            Lease::Held { router: Some(r), .. } => r,
            _ => return Err(Closed::NoLease),
        };
        let socket = self.sockets.get_mut::<dns::Socket>(self.dns);
        socket.update_servers(&[IpAddress::Ipv4(server)]);
        let q = socket.start_query(self.iface.context(), host, DnsQueryType::A).map_err(|_| Closed::DnsFailed)?;
        let start = hands::millis();
        loop {
            self.iface.poll(now(), &mut self.card, &mut self.sockets);
            match self.sockets.get_mut::<dns::Socket>(self.dns).get_query_result(q) {
                Ok(addrs) => {
                    return addrs
                        .iter()
                        .find_map(|a| match a {
                            IpAddress::Ipv4(v4) => Some(*v4),
                            #[allow(unreachable_patterns)]
                            _ => None,
                        })
                        .ok_or(Closed::DnsFailed)
                }
                Err(dns::GetQueryResultError::Pending) => {}
                Err(_) => return Err(Closed::DnsFailed),
            }
            if hands::millis().saturating_sub(start) > DNS_WAIT_MS {
                self.sockets.get_mut::<dns::Socket>(self.dns).cancel_query(q);
                return Err(Closed::DnsFailed);
            }
        }
    }

    /// One exchange: connects to host:port, sends `request`, and reads the reply into `out`
    /// until the remote closes (the request asks it to). Keys wait while the wire works.
    pub fn fetch(&mut self, host: &str, port: u16, request: &[u8], out: &mut [u8]) -> Result<Got, Closed> {
        self.cross(host, port, false, request, out)
    }

    /// One exchange, in the clear (`tls` false) or inside TLS 1.3 (`tls` true). An https://
    /// address is never quietly carried in the clear: if TLS cannot be held, the border closes.
    pub fn cross(&mut self, host: &str, port: u16, tls: bool, request: &[u8], out: &mut [u8]) -> Result<Got, Closed> {
        if !matches!(self.lease, Lease::Held { .. }) {
            return Err(Closed::NoLease);
        }
        let start = hands::millis();
        let addr = self.resolve(host)?;
        if tls {
            self.connect(addr, port)?;
            let pipe = Pipe { card: &mut self.card, iface: &mut self.iface, sockets: &mut self.sockets, tcp: self.tcp };
            let mut r = tls::exchange(pipe, host, request, out, &mut self.tls_rx[..], &mut self.tls_tx[..]);
            let mut used_tls12 = false;
            {
                let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
                if r.is_err() {
                    s.abort();
                } else {
                    s.close();
                }
            }
            for _ in 0..20 {
                self.iface.poll(now(), &mut self.card, &mut self.sockets);
            }
            // Stage 3c: fall back to TLS 1.2 on a fresh TCP connection ONLY when TLS 1.3
            // rejected the handshake itself (never on cert, signature, entropy, clock, or I/O faults).
            if r == Err(TlsFault::Handshake) {
                self.connect(addr, port)?;
                let pipe = Pipe { card: &mut self.card, iface: &mut self.iface, sockets: &mut self.sockets, tcp: self.tcp };
                r = tls::exchange_tls12(pipe, host, request, out, &mut self.tls_rx[..], &mut self.tls_tx[..]);
                used_tls12 = r.is_ok();
                {
                    let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
                    if r.is_err() {
                        s.abort();
                    } else {
                        s.close();
                    }
                }
                for _ in 0..20 {
                    self.iface.poll(now(), &mut self.card, &mut self.sockets);
                }
            }
            let (len, cut) = r.map_err(Closed::Tls)?;
            return Ok(Got { len, cut, ms: hands::millis().saturating_sub(start), addr, tls12: used_tls12 });
        }
        self.connect_start(addr, port)?;

        let mut sent = 0;
        let mut len = 0;
        let mut cut = false;
        let mut connected = false;
        let mut last = hands::millis();
        loop {
            self.iface.poll(now(), &mut self.card, &mut self.sockets);
            let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
            let t = hands::millis();
            if !connected {
                if s.may_send() {
                    connected = true;
                    last = t;
                } else if !s.is_open() || t.saturating_sub(last) > CONNECT_WAIT_MS {
                    s.abort();
                    return Err(Closed::Unreachable);
                }
            }
            if connected && sent < request.len() && s.can_send() {
                if let Ok(n) = s.send_slice(&request[sent..]) {
                    sent += n;
                    last = t;
                }
            }
            while s.can_recv() && len < out.len() {
                match s.recv_slice(&mut out[len..]) {
                    Ok(0) | Err(_) => break,
                    Ok(n) => {
                        len += n;
                        last = t;
                    }
                }
            }
            if len >= out.len() {
                cut = true;
                s.abort();
                break;
            }
            if connected && !s.may_recv() && !s.can_recv() {
                s.close();
                break; // the remote has said all it will say
            }
            if t.saturating_sub(last) > QUIET_WAIT_MS {
                s.abort();
                if len == 0 {
                    return Err(Closed::Timeout);
                }
                cut = true;
                break;
            }
        }
        // a few turns so the close reaches the remote
        for _ in 0..20 {
            self.iface.poll(now(), &mut self.card, &mut self.sockets);
        }
        Ok(Got { len, cut, ms: hands::millis().saturating_sub(start), addr, tls12: false })
    }

    /// Aborts whatever the socket held and starts a new connection from a fresh local port.
    fn connect_start(&mut self, addr: Ipv4Address, port: u16) -> Result<(), Closed> {
        self.port = if self.port >= 65000 { 49152 } else { self.port + 1 };
        self.sockets.get_mut::<tcp::Socket>(self.tcp).abort();
        self.iface.poll(now(), &mut self.card, &mut self.sockets);
        let local = self.port;
        self.sockets
            .get_mut::<tcp::Socket>(self.tcp)
            .connect(self.iface.context(), (IpAddress::Ipv4(addr), port), local)
            .map_err(|_| Closed::Unreachable)
    }

    /// Starts a connection and waits until it is established (or the border says it is not).
    fn connect(&mut self, addr: Ipv4Address, port: u16) -> Result<(), Closed> {
        self.connect_start(addr, port)?;
        let start = hands::millis();
        loop {
            self.iface.poll(now(), &mut self.card, &mut self.sockets);
            let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
            if s.may_send() {
                return Ok(());
            }
            if !s.is_open() || hands::millis().saturating_sub(start) > CONNECT_WAIT_MS {
                s.abort();
                return Err(Closed::Unreachable);
            }
        }
    }

    pub fn mac(&self) -> [u8; 6] {
        self.card.wire.mac()
    }

    /// One turn of the stack. Some(lease) when what the link has given changed.
    pub fn poll(&mut self) -> Option<Lease> {
        self.iface.poll(now(), &mut self.card, &mut self.sockets);
        let before = self.lease;
        match self.sockets.get_mut::<dhcpv4::Socket>(self.dhcp).poll() {
            Some(dhcpv4::Event::Configured(c)) => {
                self.iface.update_ip_addrs(|a| {
                    a.clear();
                    let _ = a.push(IpCidr::Ipv4(c.address));
                });
                match c.router {
                    Some(r) => {
                        let _ = self.iface.routes_mut().add_default_ipv4_route(r);
                    }
                    None => {
                        let _ = self.iface.routes_mut().remove_default_ipv4_route();
                    }
                }
                self.lease = Lease::Held { address: c.address, router: c.router, dns: c.dns_servers.first().copied() };
            }
            Some(dhcpv4::Event::Deconfigured) => {
                self.iface.update_ip_addrs(|a| a.clear());
                let _ = self.iface.routes_mut().remove_default_ipv4_route();
                self.lease = Lease::Asking;
                self.started = hands::millis();
            }
            None => {
                if self.lease == Lease::Asking && hands::millis().saturating_sub(self.started) > LEASE_WAIT_MS {
                    self.lease = Lease::Unanswered;
                }
            }
        }
        if self.lease != before { Some(self.lease) } else { None }
    }
}

pub struct Mac(pub [u8; 6]);

impl fmt::Display for Mac {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        let m = self.0;
        write!(f, "{:02x}:{:02x}:{:02x}:{:02x}:{:02x}:{:02x}", m[0], m[1], m[2], m[3], m[4], m[5])
    }
}

impl fmt::Display for Lease {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        match *self {
            Lease::Asking => write!(f, "asking the local link for a lease (DHCP)"),
            Lease::Unanswered => write!(f, "border closed [no-lease]: DHCP did not answer on the local link"),
            Lease::Held { address, router, dns } => {
                write!(f, "lease {}", address)?;
                if let Some(r) = router {
                    write!(f, " gw {}", r)?;
                }
                if let Some(d) = dns {
                    write!(f, " dns {}", d)?;
                }
                Ok(())
            }
        }
    }
}


/// The TCP socket as a blocking byte stream for TLS: each read or write turns the stack until
/// the socket can answer, and gives up with TimedOut when the remote goes quiet.
struct Pipe<'n, 's> {
    card: &'n mut Card,
    iface: &'n mut Interface,
    sockets: &'n mut SocketSet<'s>,
    tcp: SocketHandle,
}

impl embedded_io::ErrorType for Pipe<'_, '_> {
    type Error = embedded_io::ErrorKind;
}

impl embedded_io::Read for Pipe<'_, '_> {
    fn read(&mut self, buf: &mut [u8]) -> Result<usize, Self::Error> {
        if buf.is_empty() {
            return Ok(0);
        }
        let start = hands::millis();
        loop {
            self.iface.poll(now(), self.card, self.sockets);
            let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
            if s.can_recv() {
                match s.recv_slice(buf) {
                    Ok(n) if n > 0 => return Ok(n),
                    Ok(_) => {}
                    Err(_) => return Err(embedded_io::ErrorKind::ConnectionReset),
                }
            } else if !s.may_recv() {
                return Ok(0); // the remote has said all it will say
            }
            if hands::millis().saturating_sub(start) > QUIET_WAIT_MS {
                return Err(embedded_io::ErrorKind::TimedOut);
            }
        }
    }
}

impl embedded_io::Write for Pipe<'_, '_> {
    fn write(&mut self, buf: &[u8]) -> Result<usize, Self::Error> {
        if buf.is_empty() {
            return Ok(0);
        }
        let start = hands::millis();
        loop {
            self.iface.poll(now(), self.card, self.sockets);
            let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
            if !s.may_send() {
                return Err(embedded_io::ErrorKind::ConnectionReset);
            }
            if s.can_send() {
                match s.send_slice(buf) {
                    Ok(n) if n > 0 => return Ok(n),
                    Ok(_) => {}
                    Err(_) => return Err(embedded_io::ErrorKind::ConnectionReset),
                }
            }
            if hands::millis().saturating_sub(start) > QUIET_WAIT_MS {
                return Err(embedded_io::ErrorKind::TimedOut);
            }
        }
    }

    fn flush(&mut self) -> Result<(), Self::Error> {
        let start = hands::millis();
        loop {
            self.iface.poll(now(), self.card, self.sockets);
            let s = self.sockets.get_mut::<tcp::Socket>(self.tcp);
            if s.send_queue() == 0 {
                return Ok(());
            }
            if !s.may_send() {
                return Err(embedded_io::ErrorKind::ConnectionReset);
            }
            if hands::millis().saturating_sub(start) > QUIET_WAIT_MS {
                return Err(embedded_io::ErrorKind::TimedOut);
            }
        }
    }
}
