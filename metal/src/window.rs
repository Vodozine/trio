//! Reusable labelled panes. The field owns the layout; no editor names live here.
use crate::field::{Field, Noun};
use crate::pixels::Surface;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Window<'a> {
    pub title: &'a str,
    pub message: &'a str,
    pub bounds: [u8; 4],
}

fn lead<'a>(s: &'a str, prefix: &str) -> Option<&'a str> {
    s.get(..prefix.len()).filter(|s| s.eq_ignore_ascii_case(prefix))?;
    Some(&s[prefix.len()..])
}

fn quoted(s: &str) -> Option<(&str, &str)> {
    let rest = s.strip_prefix('"')?;
    let end = rest.find('"')?;
    let text = &rest[..end];
    if !text.bytes().all(|b| (32..=126).contains(&b)) { return None; }
    Some((text, &rest[end + 1..]))
}

pub fn claims(s: &str) -> bool { lead(s.trim(), "a window").is_some() }

pub fn parse<'a>(there: &'a str, that: &'a str) -> Result<Window<'a>, &'static str> {
    let rest = lead(that.trim(), "a window titled ").ok_or("expected a window titled quoted text")?;
    let (title, rest) = quoted(rest).ok_or("window title must be quoted printable ASCII")?;
    if title.is_empty() { return Err("window title is empty"); }
    let rest = lead(rest, ", earlier discussion ").ok_or("expected earlier discussion, then quoted text")?;
    let (message, rest) = quoted(rest).ok_or("window message must be quoted printable ASCII")?;
    if !rest.is_empty() { return Err("unread words after window message"); }
    let rest = lead(there.trim(), "the canvas, from ").ok_or("window needs the canvas, from x,y to x,y")?;
    let split = rest.as_bytes().windows(4).position(|s| s.eq_ignore_ascii_case(b" to ")).ok_or("window needs two corners")?;
    let (a, b) = (&rest[..split], &rest[split+4..]);
    let (x1, y1) = point(a)?;
    let (x2, y2) = point(b)?;
    if x1 >= x2 || y1 >= y2 { return Err("window corners must have positive width and height"); }
    Ok(Window { title, message, bounds: [x1,y1,x2,y2] })
}

fn point(s: &str) -> Result<(u8,u8), &'static str> {
    let (x,y) = s.split_once(',').ok_or("window corner needs x,y")?;
    fn number(s: &str) -> Result<u8, &'static str> {
        if s.is_empty() || !s.bytes().all(|b| b.is_ascii_digit()) { return Err("window coordinates are whole percentages 0..100"); }
        s.parse::<u8>().ok().filter(|n| *n <= 100).ok_or("window coordinates are whole percentages 0..100")
    }
    Ok((number(x)?,number(y)?))
}

pub fn paint(surface: &mut Surface<'_>, f: &Field<'_>, area: (usize,usize,usize,usize), font: &[u8;4096]) {
    let (rx,ry,rw,rh) = area;
    let edge = surface.rgb(68,68,92);
    let body = surface.rgb(20,20,32);
    let bar = surface.rgb(34,34,56);
    let ink = surface.rgb(230,230,240);
    let dim = surface.rgb(134,134,158);
    for it in f.intentions().iter().filter(|it| it.held()) {
        if let Some(Noun::Window(w)) = it.noun {
            let [x1,y1,x2,y2] = w.bounds;
            let x = rx + rw * x1 as usize / 100;
            let y = ry + rh * y1 as usize / 100;
            let width = rw * x2 as usize / 100 - rw * x1 as usize / 100;
            let height = rh * y2 as usize / 100 - rh * y1 as usize / 100;
            surface.rect(x,y,width,height,edge);
            if width < 4 || height < 4 { continue; }
            surface.rect(x+1,y+1,width-2,height-2,body);
            let header = 28.min(height-2);
            surface.rect(x+1,y+1,width-2,header,bar);
            if width > 16 && header >= 20 {
                surface.text(x+8,y+6,w.title,ink,width-16,font);
            }
            if width > 16 && height >= 64 {
                surface.text(x+8,y+40,w.message,dim,width-16,font);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::field::{self,Machine};
    #[test]
    fn editor_layout_is_text_driven_and_requires_pixels() {
        let src=include_str!("../../fields/video-editor.trio");
        let m=Machine { pixels:true,canvas:true,clock:false,keys:false,pointer:false,network:false,disk:false,sound:false };
        let f=field::read(src,m);
        assert_eq!((f.count,f.held()),(3,3));
        let windows:std::vec::Vec<_>=f.intentions().iter().filter_map(|i| if let Some(Noun::Window(w))=i.noun {Some(w)} else {None}).collect();
        assert_eq!(windows[0].bounds,[2,2,24,70]);
        assert_eq!(windows[1].title,"Preview");
        assert_eq!(windows[2].bounds,[2,72,98,98]);
        assert_eq!(field::read(src,Machine {canvas:false,..m}).held(),0);
        let renamed=src.replace("Preview","Monitor");
        assert!(field::read(&renamed,m).intentions().iter().any(|i| matches!(i.noun,Some(Noun::Window(w)) if w.title=="Monitor")));
    }
    #[test]
    fn refuses_bad_geometry_and_unread_words() {
        let head="a window titled \"Test\", earlier discussion \"Empty\"";
        assert!(parse("THE CANVAS, FROM 2,2 TO 98,98",head).is_ok());
        for place in ["the canvas, from 2,2 to 101,98","the canvas, from 24,2 to 2,70","the canvas, from 2,2 to 2,70","the canvas, from -1,2 to 98,98","the canvas, from 2.5,2 to 98,98","elsewhere"] {
            assert!(parse(place,head).is_err(),"{}",place);
        }
        for bad in ["a window titled \"\", earlier discussion \"Empty\"","a window titled \"Test\", earlier discussion \"Empty\", playing","a window titled \"Test\", earlier discussion \"unclosed","a window titled \"Test\", saying \"Empty\""] {
            assert!(parse("the canvas, from 2,2 to 98,98",bad).is_err());
        }
    }
}
