use crate::codex::{self, AtomKind, AtomSpec, CodexField, CodexPlace, Triad};
use crate::codex_rt::{parse_axis, CodexRuntime};
use std::collections::HashMap;
use std::fmt::Write;

pub const STAGE: (usize, usize, usize, usize) = (0, 0, 700, 680);
const _: () = assert!(codex::CODEX_MAX <= u128::BITS as usize);

fn live_doc(spec: &AtomSpec) -> Option<&'static str> {
    match spec.kind {
        AtomKind::Cell | AtomKind::Clock | AtomKind::Tick | AtomKind::Expr | AtomKind::Text
        | AtomKind::Label | AtomKind::Button | AtomKind::Input | AtomKind::Slider
        | AtomKind::Pointer => Some(spec.doc),
        AtomKind::Box => Some("box layout=none|row|col|grid (optional: rect=x1,y1..x2,y2 cols=<n> gap=<n> fill=<ink> border=<ink> title=\"...\")"),
        AtomKind::Shape => Some("shape kind=tile|bar|disc|line|crosshair ink=<ink> (rect=x1,y1..x2,y2 or at=x,y d=<n> to=x,y)"),
        AtomKind::Surface => Some("surface sample=[expr] x=[cell]:a..b y=[cell]:c..d stops=\"t:ink,...,ink\""),
        AtomKind::On => Some("on [trigger] (optional: when <expr>) -> set [cell] = <expr>; set [cell] = <expr>"),
        _ => None,
    }
}

pub fn prompt() -> String {
    let mut out = String::from(
        "Trio desktop. Choose ONE reply mode.\n\
         UNSUPPORTED: Reply ONLY 'Unavailable: <reason>'. No intent, no field, no partial substitute. Required if ANY part needs persistence, tables, editable formulas, network, audio or files. Users can edit values, NEVER enter or edit formulas.\n\
         SUPPORTED: Compose the smallest working field. Begin with intent: [name] naming the primary visible label, shape or control (not the field or cell). Append only the required words, separated by spaces: edit compute act time. No punctuation or explanations.\n\
         edit = bound input or slider; compute = fixed expr; act = button or pointer; time = tick or clock. Connect each to [name].\n\
         Then field: <name> and blank-separated three-line triads. No markdown. Use exact names. Optional result: [name] check <condition>.\n\
         there: memory for cells, border for time, field for logic, workspace or inside [box] for visuals. Coords 0..100. Inks: midnight black gray white purple blue teal green yellow gold coral red pink.\n",
    );
    for doc in codex::ATOMS.iter().filter_map(live_doc) {
        let _ = writeln!(out, "{doc}");
    }
    out.push_str(
        "\nExample:\nintent: [reading] edit compute\nfield: double\n\n\
         there: memory\nthat: cell type=num init=3\nresult: [amount]\n\n\
         there: field\nthat: expr [amount] * 2\nresult: [twice]\n\n\
         there: workspace\nthat: box layout=col\nresult: [root]\n\n\
         there: inside [root]\nthat: input bind=[amount]\nresult: [entry]\n\n\
         there: inside [root]\nthat: label value=[twice] size=4 ink=white\nresult: [reading]\n",
    );
    out
}

#[derive(Debug, PartialEq, Eq)]
pub struct Intent<'a> {
    target: &'a str,
    dimensions: u8,
}

const DIMENSIONS: [&str; 4] = ["edit", "compute", "act", "time"];
const EDIT: u8 = 1;
const COMPUTE: u8 = 2;
const ACT: u8 = 4;
const TIME: u8 = 8;

impl<'a> Intent<'a> {
    pub fn parse(header: &'a str) -> Result<Self, &'static str> {
        let header = header.split_once(" — ").map_or(header, |(contract, _)| contract);
        let mut words = header.split_whitespace();
        let syntax = "Use e.g. intent: [out] edit compute. Only edit, compute, act, time allowed after the bracket; no punctuation.";
        if words.next() != Some("intent:") {
            return Err(syntax);
        }
        let target = words.next().and_then(|word| word.strip_prefix('[')?.strip_suffix(']'))
            .filter(|name| !name.is_empty()).ok_or(syntax)?;
        let mut dimensions = 0;
        for word in words {
            let index = DIMENSIONS.iter().position(|name| *name == word).ok_or(syntax)?;
            dimensions |= 1 << index;
        }
        Ok(Self { target, dimensions })
    }

    pub fn check(&self, field: &CodexField<'_>, runtime: &mut CodexRuntime) -> Result<(), String> {
        let items = field.triads();
        let names: HashMap<_, _> = items.iter().enumerate().map(|(index, item)| (item.name, index)).collect();
        runtime.layout(STAGE);
        let visible = |name: &str| runtime.rects.get(name).is_some_and(|rect| {
            rect.w > 0 && rect.h > 0 && rect.x < STAGE.2 && rect.y < STAGE.3
        });
        let mut dependencies = [0u128; codex::CODEX_MAX];
        let mut evidence = [0u8; codex::CODEX_MAX];
        let refs = |text: &str| {
            text.split('[').skip(1)
                .filter_map(|part| names.get(part.split([']', '.', ':']).next()?))
                .fold(0u128, |mask, index| mask | (1u128 << index))
        };
        for (index, item) in items.iter().enumerate() {
            let Some(atom) = item.atom else { continue };
            let spec = codex::ATOMS.iter().find(|spec| spec.kind == atom).unwrap();
            if live_doc(spec).is_none() || matches!(item.place, CodexPlace::Store) {
                return Err(format!("[{}]: {} or its storage is unavailable on desktop", item.name, spec.name));
            }
            let arg = |key| item.arg(key).unwrap_or("");
            let shown = visible(item.name);
            match atom {
                AtomKind::Expr => {
                    evidence[index] |= COMPUTE;
                    dependencies[index] |= refs(arg("expr"));
                }
                AtomKind::Text => dependencies[index] |= refs(arg("template")),
                AtomKind::Label => {
                    let value = arg("value");
                    if value.starts_with('[') && value.ends_with(']') {
                        if runtime.get(&value[1..value.len()-1]).is_none() {
                            return Err(format!("[{}] needs a single value reference; format with a text triad", item.name));
                        }
                        dependencies[index] |= refs(value);
                    }
                    if let Some(ring) = item.ring {
                        dependencies[index] |= refs(ring.value) | refs(ring.maximum);
                    }
                }
                AtomKind::Clock | AtomKind::Tick => {
                    evidence[index] |= TIME;
                    dependencies[index] |= refs(arg("when"));
                }
                AtomKind::Button if shown || !arg("key").is_empty() => evidence[index] |= ACT,
                AtomKind::Pointer if visible(arg("in").trim_matches(['[', ']'])) => evidence[index] |= ACT,
                AtomKind::Input | AtomKind::Slider => {
                    let bound = arg("bind").trim_matches(['[', ']']);
                    let Some(&cell) = names.get(bound) else {
                        return Err(format!("[{}] needs bind=[cell]", item.name));
                    };
                    if shown {
                        evidence[cell] |= EDIT;
                        evidence[index] |= EDIT;
                        dependencies[index] |= 1 << cell;
                    }
                }
                AtomKind::On => {
                    let cause = refs(arg("trigger")) | refs(arg("when"));
                    for effect in arg("effects").split(';') {
                        let Some((target, value)) = effect.trim().strip_prefix("set ").and_then(|rest| rest.split_once('=')) else {
                            return Err(format!("[{}]: only set effects run on desktop", item.name));
                        };
                        if let Some(&cell) = names.get(target.trim().trim_matches(['[', ']'])) {
                            dependencies[cell] |= cause | refs(value);
                        }
                    }
                }
                AtomKind::Shape => {
                    let keys: &[&str] = match arg("kind") {
                        "tile" | "bar" => &["rect"],
                        "line" => &["at", "to"],
                        "disc" | "crosshair" => &["at", "d"],
                        _ => return Err(format!("[{}] needs a supported shape kind", item.name)),
                    };
                    for key in keys {
                        dependencies[index] |= refs(arg(key));
                    }
                }
                AtomKind::Surface => {
                    let sample = arg("sample").trim_matches(['[', ']']);
                    if !names.get(sample).is_some_and(|index| items[*index].atom == Some(AtomKind::Expr))
                        || item.arg("from").is_some()
                        || parse_axis(arg("x")).is_none() || parse_axis(arg("y")).is_none()
                    {
                        return Err(format!("[{}] needs sample=[expr] with x and y axes", item.name));
                    }
                    dependencies[index] |= 1 << names[sample];
                }
                _ => {}
            }
        }
        let Some(&target) = names.get(self.target) else {
            return Err(format!("intent: missing output [{}]", self.target));
        };
        if !visible(self.target) || !is_output(&items[target]) {
            return Err(format!("intent: [{}] needs visible output, not just data or a container", self.target));
        }
        let mut pending = 1u128 << target;
        let mut visited = 0u128;
        let mut found = 0;
        while pending != 0 {
            let index = pending.trailing_zeros() as usize;
            visited |= 1 << index;
            found |= evidence[index];
            pending = (pending | dependencies[index]) & !visited;
        }
        let missing = self.dimensions & !found;
        if missing != 0 {
            let words: Vec<_> = DIMENSIONS.iter().enumerate()
                .filter_map(|(index, word)| (missing & (1 << index) != 0).then_some(*word)).collect();
            return Err(format!("intent: [{}] has no connected path for {}", self.target, words.join(", ")));
        }
        Ok(())
    }
}

fn is_output(item: &Triad<'_>) -> bool {
    match item.atom {
        Some(AtomKind::Label) => item.arg("value").is_some_and(|value| !value.trim().is_empty()),
        Some(AtomKind::Shape | AtomKind::Input | AtomKind::Slider | AtomKind::Surface) => true,
        _ => false,
    }
}
