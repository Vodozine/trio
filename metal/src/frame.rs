//! A real still video frame across the existing HTTP border. No codec, disk or hardware.
use crate::field::{Field, Noun, Place, Why};
use crate::pixels::Surface;

// Prototype receive budget, not a language-level image-size law.
pub const MAX_PIXELS: usize = 320 * 240;
pub const MAX_BYTES: usize = 54 + MAX_PIXELS * 3;

pub fn claims(s: &str) -> bool { s.get(..13).map_or(false, |s| s.eq_ignore_ascii_case("a video frame")) }

pub fn parse(s: &str) -> Result<&str, &'static str> {
    let s=s.trim();
    let prefix="a video frame from ";
    if !s.get(..prefix.len()).map_or(false, |s| s.eq_ignore_ascii_case(prefix)) { return Err("expected a video frame from http://host/path"); }
    let url=&s[prefix.len()..];
    if url.len()>crate::http::MAX_URL || !url.bytes().all(|b| (33..=126).contains(&b)) || url.contains('@') || url.contains('#') { return Err("frame URL must be printable HTTP without credentials or fragment"); }
    let u=crate::http::parse(url).map_err(|_| "invalid frame URL")?;
    if u.https || u.port==0 { return Err("frame gangway requires plain HTTP"); }
    Ok(url)
}

/// Strict, length-delimited HTTP, deliberately without redirects/chunking/compression.
pub fn body(raw: &[u8], cut: bool) -> Result<(usize,usize), &'static str> {
    if cut { return Err("frame HTTP reply exceeds receive budget or timed out"); }
    let end=raw.windows(4).position(|s| s==b"\r\n\r\n").ok_or("incomplete frame HTTP headers")?;
    if end>4096 { return Err("frame HTTP headers exceed budget"); }
    let text=core::str::from_utf8(&raw[..end]).map_err(|_| "invalid frame HTTP headers")?;
    let mut lines=text.split("\r\n");
    let mut status=lines.next().unwrap_or("").split_whitespace();
    if !matches!(status.next(),Some("HTTP/1.0" | "HTTP/1.1")) || status.next()!=Some("200") { return Err("frame ship returned non-200 HTTP status"); }
    let (mut length,mut content_type)=(None,None);
    for line in lines {
        let (name,value)=line.split_once(':').ok_or("invalid frame HTTP header")?;
        let value=value.trim();
        if name.eq_ignore_ascii_case("content-length") {
            if length.is_some() || value.is_empty() || !value.bytes().all(|b| b.is_ascii_digit()) { return Err("invalid or duplicate frame content length"); }
            length=Some(value.parse::<usize>().map_err(|_| "invalid frame content length")?);
        } else if name.eq_ignore_ascii_case("content-type") {
            if content_type.is_some() { return Err("duplicate frame content type"); }
            content_type=Some(value);
        } else if name.eq_ignore_ascii_case("transfer-encoding") { return Err("chunked frame delivery is not held");
        } else if name.eq_ignore_ascii_case("content-encoding") && !value.eq_ignore_ascii_case("identity") { return Err("compressed frame HTTP is not held"); }
    }
    if !content_type.map_or(false,|s| s.eq_ignore_ascii_case("image/bmp")) { return Err("frame ship did not deliver image/bmp"); }
    let length=length.ok_or("frame ship omitted content length")?;
    if length>MAX_BYTES { return Err("frame exceeds receive budget"); }
    let start=end+4;
    if raw.len()-start!=length { return Err("frame HTTP body is incomplete or has extra bytes"); }
    Ok((start,raw.len()))
}

#[derive(Clone,Copy)]
pub struct Bmp<'a> { pub bytes:&'a [u8],pub width:usize,pub height:usize,stride:usize }
pub fn decode(b:&[u8]) -> Result<Bmp<'_>, &'static str> {
    if b.len()<54 || &b[..2]!=b"BM" { return Err("frame is not a complete BMP"); }
    let u16at=|p| u16::from_le_bytes([b[p],b[p+1]]);
    let u32at=|p| u32::from_le_bytes([b[p],b[p+1],b[p+2],b[p+3]]);
    let width=u32at(18) as usize;
    let height=u32at(22) as usize;
    if u32at(2) as usize!=b.len() || u32at(10)!=54 || u32at(14)!=40 || u16at(26)!=1 || u16at(28)!=24 || u32at(30)!=0 || u32at(46)!=0 || u32at(50)!=0 { return Err("frame requires canonical uncompressed 24-bit BMP"); }
    if width==0 || height==0 || width>MAX_PIXELS || height>MAX_PIXELS || width.checked_mul(height).map_or(true,|n| n>MAX_PIXELS) { return Err("frame dimensions exceed pixel budget"); }
    let stride=(width*3+3)&!3;
    let n=stride.checked_mul(height).ok_or("frame dimensions overflow")?;
    if n+54!=b.len() || b.len()>MAX_BYTES || (u32at(34)!=0 && u32at(34) as usize!=n) { return Err("frame pixels are incomplete or exceed budget"); }
    Ok(Bmp {bytes:b,width,height,stride})
}
impl Bmp<'_> {
    pub fn pixel(&self,x:usize,y:usize) -> (u8,u8,u8) {
        let i=54+(self.height-1-y)*self.stride+x*3;
        (self.bytes[i+2],self.bytes[i+1],self.bytes[i])
    }
}

pub fn apply(f:&mut Field<'_>,error:Option<&'static str>) {
    if let Some(reason)=error {
        for it in &mut f.all[..f.count] {
            if it.held() && matches!(it.noun,Some(Noun::Frame {..})) { it.why=Some(Why::Frame(reason)); }
        }
    }
}

pub fn paint(surface:&mut Surface<'_>,f:&Field<'_>,bytes:&[u8],area:(usize,usize,usize,usize),error:Option<&str>,font:&[u8;4096]) {
    for it in f.intentions() {
        let Some(Noun::Frame {..})=it.noun else {continue};
        let Place::Inside(target)=it.place else {continue};
        let Some(w)=f.intentions().iter().find_map(|i| if i.held() && i.name().eq_ignore_ascii_case(target) {if let Some(Noun::Window(w))=i.noun {Some(w)} else {None}} else {None}) else {continue};
        let (rx,ry,rw,rh)=area;
        let [x1,y1,x2,y2]=w.bounds;
        let x=rx+rw*x1 as usize/100+2;
        let y=ry+rh*y1 as usize/100+30;
        let width=(rw*x2 as usize/100).saturating_sub(rw*x1 as usize/100+4);
        let height=(rh*y2 as usize/100).saturating_sub(rh*y1 as usize/100+32);
        if width==0 || height==0 {continue;}
        let black=surface.rgb(0,0,0);
        surface.rect(x,y,width,height,black);
        if let Some(reason)=error {
            if width>16 && height>=24 {let ink=surface.rgb(242,125,114);surface.text(x+8,y+8,reason,ink,width-16,font);}
        } else if it.held() {
            if let Ok(bmp)=decode(bytes) {
                let (dw,dh)=fit(bmp.width,bmp.height,width,height);
                let (ox,oy)=(x+(width-dw)/2,y+(height-dh)/2);
                for dy in 0..dh {for dx in 0..dw {
                    let (r,g,b)=bmp.pixel(dx*bmp.width/dw,dy*bmp.height/dh);
                    let ink=surface.rgb(r,g,b);
                    surface.rect(ox+dx,oy+dy,1,1,ink);
                }}
            }
        }
    }
}

pub fn fit(w:usize,h:usize,bw:usize,bh:usize)->(usize,usize) {
    if w*bh>h*bw {(bw,(h*bw/w).max(1))} else {((w*bh/h).max(1),bh)}
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::field::{self,Machine};
    fn bmp() -> std::vec::Vec<u8> {
        let mut b=std::vec![0;70];b[..2].copy_from_slice(b"BM");
        for (p,n) in [(2,70u32),(10,54),(14,40),(18,2),(22,2),(34,16)] {b[p..p+4].copy_from_slice(&n.to_le_bytes());}
        b[26]=1;b[28]=24;
        b[54..70].copy_from_slice(&[255,0,0,255,255,255,0,0,0,0,255,0,255,0,0,0]);b
    }
    #[test] fn bmp_orientation_padding_and_budgets() {
        let good=bmp();let image=decode(&good).unwrap();
        assert_eq!(image.pixel(0,0),(255,0,0));assert_eq!(image.pixel(1,0),(0,255,0));
        assert_eq!(image.pixel(0,1),(0,0,255));assert_eq!(image.pixel(1,1),(255,255,255));
        for len in 0..good.len() {assert!(decode(&good[..len]).is_err());}
        for (offset,value) in [(10,55),(14,108),(18,0),(22,u32::MAX),(30,1),(34,1),(46,4)] {
            let mut b=good.clone();b[offset..offset+4].copy_from_slice(&value.to_le_bytes());assert!(decode(&b).is_err());
        }
        assert_eq!(fit(320,180,400,400),(400,225));
        assert_eq!(fit(100,200,400,200),(100,200));
    }
    #[test] fn http_frame_contract_refuses_partial_and_ambiguous_replies() {
        let good=bmp();
        fn reply(head:&str,b:&[u8])->std::vec::Vec<u8> {let mut raw=head.as_bytes().to_vec();raw.extend_from_slice(b);raw}
        let raw=reply("HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\nContent-Length: 70\r\n\r\n",&good);
        let range=body(&raw,false).unwrap();assert!(decode(&raw[range.0..range.1]).is_ok());
        assert!(body(&raw,true).is_err());
        for head in [
            "HTTP/1.1 404 Missing\r\nContent-Type: image/bmp\r\nContent-Length: 70\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: 70\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\nContent-Length: 71\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\nContent-Length: 69\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\nContent-Length: 70\r\nContent-Length: 70\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\nContent-Length: 70\r\nContent-Encoding: gzip\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: image/bmp\r\nContent-Length: 70\r\nTransfer-Encoding: chunked\r\n\r\n",
        ] {assert!(body(&reply(head,&good),false).is_err(),"{}",head);}
    }
    #[test] fn frame_grammar_targets_a_window_and_never_claims_uncrossed_pixels() {
        let src=include_str!("../../fields/video-editor-frame.trio");
        let m=Machine {pixels:true,canvas:true,clock:false,keys:false,pointer:false,network:true,disk:false,sound:false};
        let mut f=field::read(src,m);assert_eq!(f.held(),4);
        apply(&mut f,Some("frame not fetched"));assert_eq!(f.held(),3);
        assert_eq!(field::read(src,Machine {network:false,..m}).held(),3);
        for (a,b) in [("inside [preview-window]","inside [missing]"),("http://10.0.2.2:8790","https://10.0.2.2:8790"),("inside [preview-window]","the canvas")] {assert_eq!(field::read(&src.replace(a,b),m).held(),3);}
        let dup=std::format!("{}\nthere: inside [preview-window]\nthat: a video frame from http://10.0.2.2:8790/frame?clip=sample&at_ms=0\nresult: [other-frame]\n",src);
        assert_eq!(field::read(&dup,m).held(),3);
        for url in ["a video frame from http://a@b/","a video frame from http://a/#b","a video frame from http://a/ with extra words"] {assert!(parse(url).is_err());}
    }
}
