"""Manual experiment. Compile several PVS loop shapes from fixed source revisions."""
from pathlib import Path
from shutil import copytree
import sys

root = Path(sys.argv[1])
new = root / "current"
direct = (new / "direct.blood").read_text()
before = Path("Tools/native/pvs-core/direct.blood").read_text()
first = (root / "first" / "direct.blood").read_text()
encoding = "// The ABI accepts byte-aligned buffers."


def write(label, text):
    folder = root / label
    copytree(new, folder)
    (folder / "direct.blood").write_text(text)


def with_blocks(text):
    return text[:text.index(encoding)] + direct[direct.index(encoding):]


def skip_unchanged(text):
    marker = "    if entered_since_last_sent {"
    assert text.count(marker) == 1
    return text.replace(marker, """    if !entered_since_last_sent
        && !run.requested_full
        && meta.last_modified <= run.from_tick
        && d.entity_last_acked >= run.from_tick
        && d.last_left_view < run.from_tick {
        run.seen_bits[w] = updated_word
        run.indices.push(idx)
        return true
    }
""" + marker)


def select_old(text):
    start = "    let entering = entered_since_last_sent"
    end = "    if entered_since_last_sent {"
    action = "    let action = if run.requested_full"
    close = "fn direct_add_entity(mut run:"
    state = before[before.index(action):before.index(close)].replace("run.seen_bits[w] | bit", "updated_word")
    text = text[:text.index("// Pirate: decide")] + "@inline\n" + text[text.index("fn direct_add_entity_with_meta("):]
    text = text.replace(end, before[before.index(start):before.index(end)] + end)
    return text[:text.index("    run.seen_bits[w] = updated_word")] + state + text[text.index(close):]


write("only-blocks", with_blocks(before))
write("reader-blocks", with_blocks(first))
write("old-selection", select_old(direct))
write("steady", skip_unchanged(direct))
write("prealloc", direct.replace("Vec.with_capacity<u32>(256)", "Vec.with_capacity<u32>(4096)"))
