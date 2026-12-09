"""Builds the interface icons of x360ce v3 and v4 from the IconExperience G2 collection.

Every icon is G2's own PNG in the standard style at each size it is shown at, recoloured pastel, so
the shapes are G2's hand-tuned pixels and every icon softens by the same measure. Two sets are made:

- Light theme: soft pastel. Only colours move; G2's greys and whites keep the contrast they were
  drawn with.
- Dark theme: pastel, with G2's dark greys lifted so they show on a dark background, except in the
  icons where a dark grey is a symbol on a light shape (the warning mark, the help badge and the
  oscilloscope screen). Empty check boxes are dark inside, as Windows draws them in that theme.

Each icon is written once, at twice the size it shows at 100% (32 pixels; the help bulb 48): light under
Resources/Images/{shared,v3,v4}/icons, dark under icons/dark, with the same file name. The program brings it
down to the screen's size, which is a whole number of pixels at every zoom level. Properties/Resources.resx
names the light icon, and Properties/Icons.resx, which this script writes, the dark one. An icon that Resources.resx
names from Resources/Images/icons/png is the owner's own, drawn once for both themes: the script writes no picture for
it, and lists the same file as its dark one. The list also holds the
dark controller glyphs that build_controller.py writes, so run that first.

The controls of the JocysCom class library (the issues list, the hardware list and the message box)
take their icons from the library itself. Those are written the same way under Controls/Themes/Images
of the library, both themes listed in Controls/Themes/ThemeResourceManager.resx: into
the copy of the library in Engine/JocysCom, and with --core into the library's own folder as well.

A colour moves in OKLCH: lightness rises towards white by K_L of the distance, chroma is multiplied
by K_C, and the hue stays. Three icons G2 does not have are put together from G2 parts: a folder with
a magnifier, a floppy disk with a plus, and a check box with a filled square. The record dot is a flat
circle in its own colour, the same in both themes, and is not recoloured; so is the stop square that takes
its place while recording, as wide as the dot. The greyed "off" icons are
made from the icon they switch off.

The G2 collection is licensed and not part of this repository. Point the script at its PNG folder of
the standard style, the one holding the 16x16, 24x24, ... folders:

    python scripts/art/build_icons.py --g2 "<IconExperience>/iconex_g2/g_collection/g_collection_png/standard"

Needs Python 3 with Pillow and NumPy.
"""
import argparse
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

# Program icon -> (folder under Resources/Images, G2 icon). A G2 name starting with "@" is put
# together below; "@off:name" is the greyed G2 icon.
ICONS = {
    "add_16x16": ("shared", "plus"),
    "arrow_right_16x16": ("shared", "nav_right"),
    "arrow_right_gray_16x16": ("shared", "arrow_right"),
    "bullet_ball_glass_red_16x16": ("shared", "@record"),
    "check_16x16": ("shared", "check"),
    "check_disabled_16x16": ("shared", "@off:check"),
    "checkbox_16x16": ("shared", "checkbox"),
    "checkbox_unchecked_16x16": ("shared", "checkbox_unchecked"),
    "checkbox_undefined_16x16": ("shared", "@undefined"),
    "data_into_16x16": ("shared", "import"),
    "data_out_16x16": ("shared", "export"),
    "delete_16x16": ("shared", "delete"),
    "exit_16x16": ("shared", "door_exit"),
    "fix_16x16": ("shared", "sign_warning"),
    "folder_16x16": ("shared", "folder"),
    "folder_view_16x16": ("shared", "@folder_view"),
    "launch_16x16": ("shared", "media_play"),
    "map_to_16x16": ("shared", "arrow_into"),
    "online_help_16x16": ("shared", "help_earth"),
    "refresh_16x16": ("shared", "refresh"),
    "remove_16x16": ("shared", "minus"),
    "reset_16x16": ("shared", "undo"),
    "save_16x16": ("shared", "floppy_disk"),
    "tip_24x24": ("shared", "information"),
    "cloud_computing_download_16x16": ("v4", "cloud_download"),
    "cloud_computing_upload_16x16": ("v4", "cloud_upload"),
    "edit_note_16x16": ("v4", "edit"),
    "enable_16x16": ("v4", "checks"),
    "error_16x16": ("v4", "error"),
    "fix_off_16x16": ("v4", "@off:sign_warning"),
    "hardware_16x16": ("v4", "toolbox"),
    "information_16x16": ("v4", "information"),
    "nav_down_16x16": ("v4", "nav_down"),
    "nav_up_16x16": ("v4", "nav_up"),
    "ok_16x16": ("v4", "ok"),
    "ok_off_16x16": ("v4", "@off:ok"),
    "stop_16x16": ("v4", "@stop"),
    "test_16x16": ("v4", "window_oscillograph"),
    "load_16x16": ("v3", "inbox_out"),
    "save_add_16x16": ("v3", "@save_add"),
}

# Library icon -> G2 icon, for the controls of the JocysCom class library.
LIBRARY_ICONS = {
    "clean_16x16": "broom",
    "device_list_16x16": "list_style_bullets",
    "device_tree_16x16": "text_tree",
    "disable_16x16": "switch_off",
    "enable_16x16": "switch_on",
    "exception_16x16": "window_warning",
    "ignore_16x16": "@ignore",
    "logs_16x16": "document_text",
    "MessageBoxIcon_Error_32x32": "error",
    "MessageBoxIcon_Information_32x32": "information",
    "MessageBoxIcon_Question_32x32": "question",
    "MessageBoxIcon_Warning_32x32": "sign_warning",
    "refresh_16x16": "refresh",
    "remove_16x16": "delete",
    "scan_16x16": "magnifying_glass",
}

# Soft pastel for the light theme, pastel for the dark one: (K_L, K_C).
LIGHT = (0.20, 0.70)
DARK = (0.30, 0.55)

# Icons whose dark greys are a symbol on a light shape: lifting them would erase the symbol.
KEEP_DARK = {"sign_warning", "help_earth", "window_oscillograph"}

# Check boxes whose white inside would glare in the dark theme: there it takes the dark colour of a
# text box (#2D2D2D), as the check boxes Windows draws in that theme do.
DARK_INSIDE = {"checkbox_unchecked", "@undefined"}

# Icons drawn in their final colour, the same in both themes, which are not made pastel.
AS_DRAWN = {"@record", "@stop"}

# The colour of the record dot and of the stop square.
RECORD = (0xFF, 0x6B, 0x66)

# Sizes G2 ships, the ones between are reduced from the next larger.
G2_SIZES = (16, 24, 32, 48, 64, 128, 256)

DRAWING = "System.Drawing, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a"


# --- Colour ---------------------------------------------------------------------------------------

def _to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def _to_srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def _oklab(rgb):
    lms = np.cbrt(_to_linear(rgb) @ np.array([[0.4122214708, 0.2119034982, 0.0883024619],
                                              [0.5363325363, 0.6806995451, 0.2817188376],
                                              [0.0514459929, 0.1073969566, 0.6299787005]]))
    return lms @ np.array([[0.2104542553, 1.9779984951, 0.0259040371],
                           [0.7936177850, -2.4285922050, 0.7827717662],
                           [-0.0040720468, 0.4505937099, -0.8086757660]])


def _from_oklab(lab):
    lms = (lab @ np.array([[1.0, 1.0, 1.0],
                           [0.3963377774, -0.1055613458, -0.0894841775],
                           [0.2158037573, -0.0638541728, -1.2914855480]])) ** 3
    return _to_srgb(lms @ np.array([[4.0767416621, -1.2684380046, -0.0041960863],
                                    [-3.3077115913, 2.6097574011, -0.7034186147],
                                    [0.2309699292, -0.3413193965, 1.7076147010]]))


def pastel(image, k_l, k_c, lift_greys):
    """Moves colours towards pastel; with lift_greys, dark greys are lifted for a dark background.

    Pixels lighten in proportion to their chroma, so greys and whites keep their lightness. Lifted,
    a grey's lightness L becomes 0.58 + (L - 0.30) * 0.6: white stays white, and the light and dark
    halves of G2's two-tone shading stay apart.
    """
    a = np.asarray(image.convert("RGBA")).astype(np.float64) / 255
    lab = _oklab(a[..., :3])
    chroma = np.hypot(lab[..., 1], lab[..., 2])
    light = lab[..., 0]
    lab[..., 0] = light + (1 - light) * k_l * np.clip(chroma / 0.10, 0, 1)
    if lift_greys:
        grey = np.clip(1 - chroma / 0.06, 0, 1)
        lifted = np.where(light >= 0.30, 0.58 + (light - 0.30) * 0.6, light * 0.58 / 0.30)
        lab[..., 0] = lab[..., 0] * (1 - grey) + lifted * grey
    lab[..., 1:] *= k_c
    a[..., :3] = _from_oklab(lab)
    return Image.fromarray((a * 255 + 0.5).astype(np.uint8), "RGBA")


def dark_inside(image):
    """Turns the white and near-white greys dark: lightness L becomes 0.30 + (1 - L), so white
    becomes the dark theme's text box colour and G2's two shades inside stay apart."""
    a = np.asarray(image.convert("RGBA")).astype(np.float64) / 255
    lab = _oklab(a[..., :3])
    pale = (np.hypot(lab[..., 1], lab[..., 2]) < 0.04) & (lab[..., 0] > 0.80)
    lab[..., 0] = np.where(pale, 0.30 + (1 - lab[..., 0]), lab[..., 0])
    a[..., :3] = _from_oklab(lab)
    return Image.fromarray((a * 255 + 0.5).astype(np.uint8), "RGBA")


def greyed(image):
    """The switched-off look: grey and partly see-through, so it suits both backgrounds."""
    a = np.asarray(image.convert("RGBA")).astype(np.float64)
    a[..., :3] = (a[..., :3] @ np.array([0.299, 0.587, 0.114]))[..., None]
    a[..., 3] *= 0.55
    return Image.fromarray((a + 0.5).astype(np.uint8), "RGBA")


# --- G2 pictures and the ones put together --------------------------------------------------------

class G2:
    def __init__(self, folder):
        self.folder = Path(folder)

    def icon(self, name, size):
        """G2's PNG at that size, or the next larger size reduced smoothly."""
        exact = self.folder / f"{size}x{size}" / f"{name}.png"
        if exact.exists():
            return Image.open(exact).convert("RGBA")
        larger = min(s for s in G2_SIZES if s > size)
        image = Image.open(self.folder / f"{larger}x{larger}" / f"{name}.png").convert("RGBA")
        return image.resize((size, size), Image.LANCZOS)

    def overlay(self, base, part, size, share=0.625):
        """Puts a smaller G2 icon in the bottom-right corner, with a one-pixel gap cut around it."""
        s = round(size * share)
        small = self.icon(part, s) if s >= 16 else self.icon(part, 16).resize((s, s), Image.LANCZOS)
        place = (size - s, size - s)
        mask = Image.new("L", (size, size), 0)
        mask.paste(small.getchannel("A"), place)
        gap = np.asarray(mask.filter(ImageFilter.MaxFilter(3))).astype(np.float64) / 255
        out = base.copy()
        out.putalpha(Image.fromarray((np.asarray(out.getchannel("A")) * (1 - gap)).astype(np.uint8)))
        out.alpha_composite(small, place)
        return out

    def undefined_box(self, size):
        """G2's empty check box with a filled square in the middle, in G2's check box greens."""
        box = self.icon("checkbox_unchecked", size)
        inner = max(4, round(size * 0.375))
        o = (size - inner) // 2
        d = ImageDraw.Draw(box)
        d.rectangle([o, o, o + inner - 1, o + inner - 1], fill=(0x38, 0x8d, 0x3c, 255))
        d.rectangle([o + 1, o + 1, o + inner - 2, o + inner - 2], fill=(0x42, 0x9f, 0x46, 255))
        return box

    @staticmethod
    def record_dot(size):
        """A flat dot in RECORD, without a rim or shade, three quarters of the icon wide. Every pixel is RECORD,
        and its alpha is how much of it the circle covers, counted at eight times the size, so the edge is smooth
        and takes no other colour."""
        z = 8
        full = size * z
        m = round(full * 0.125)
        circle = Image.new("L", (full, full), 0)
        ImageDraw.Draw(circle).ellipse([m, m, full - m - 1, full - m - 1], fill=255)
        dot = Image.new("RGBA", (size, size), RECORD + (255,))
        dot.putalpha(circle.resize((size, size), Image.BOX))
        return dot

    @staticmethod
    def stop_square(size):
        """A flat square in RECORD, in the middle of the icon and as wide as the record dot: 12 pixels of 16 at 100%, on
        whole pixels at 100%, 150% and 200%. Its corner pixels at 100% are left out, which takes the sharpness off the
        corners."""
        side = round(size * 0.75)
        m = (size - side) // 2
        c = size // 16
        square = Image.new("L", (size, size), 0)
        d = ImageDraw.Draw(square)
        d.rectangle([m, m, m + side - 1, m + side - 1], fill=255)
        for x in (m, m + side - c):
            for y in (m, m + side - c):
                d.rectangle([x, y, x + c - 1, y + c - 1], fill=0)
        stop = Image.new("RGBA", (size, size), RECORD + (255,))
        stop.putalpha(square)
        return stop

    def source(self, recipe, size):
        if recipe == "@record":
            return self.record_dot(size)
        if recipe == "@stop":
            return self.stop_square(size)
        if recipe == "@undefined":
            return self.undefined_box(size)
        if recipe == "@folder_view":
            return self.overlay(self.icon("folder", size), "magnifying_glass", size, 0.6875)
        if recipe == "@save_add":
            return self.overlay(self.icon("floppy_disk", size), "plus", size)
        if recipe == "@ignore":
            return self.overlay(self.icon("document_text", size), "sign_forbidden", size)
        return self.icon(recipe.replace("@off:", ""), size)


def build(g2, recipe, size, dark):
    if recipe in AS_DRAWN:
        return g2.source(recipe, size)
    k_l, k_c = DARK if dark else LIGHT
    lift = dark and recipe.replace("@off:", "") not in KEEP_DARK
    image = pastel(g2.source(recipe, size), k_l, k_c, lift)
    if dark and recipe in DARK_INSIDE:
        image = dark_inside(image)
    return greyed(image) if recipe.startswith("@off:") else image


def sizes_of(key):
    """The one size written: twice the size the key says it shows at 100%."""
    base = int(re.search(r"_(\d+)x\d+$", key).group(1))
    return [base * 2]


def file_name(key, size):
    return f"{key.rsplit('_', 1)[0]}_{size}x{size}.png"


# --- Resource lists -------------------------------------------------------------------------------

def write_icons_resx(repo, app):
    """Properties/Icons.resx of a program: the dark pictures."""
    properties = repo / f"App.{app}" / "Properties"
    resources = (properties / "Resources.resx").read_text(encoding="utf-8-sig")
    header = resources[:resources.index("<data name=", resources.index("</xsd:schema>"))].rstrip(" ")
    entries = []
    own = own_entries(resources)
    for key, (folder, _) in ICONS.items():
        name = file_name(key, sizes_of(key)[0])
        # A shared icon is listed for the programs whose Resources.resx names it, unless the program has its own.
        if folder not in ("shared", app) or f'<data name="{name[:-4]}"' not in resources or name[:-4] in own:
            continue
        entries.append((name[:-4] + "_dark", f"..\\..\\Resources\\Images\\{folder}\\icons\\dark\\" + name))
    entries += [(name + "_dark", file) for name, file in own.items()]
    entries += glyph_entries(repo, resources)
    write_resx(properties / "Icons.resx", header, entries)
    return len(entries)


def own_entries(resources):
    """The icons Resources.resx names from Resources/Images/icons/png, the owner's own: drawn once for both themes, so the
    same file is the dark picture too."""
    pattern = r'<data name="(\w+)" type="System\.Resources\.ResXFileRef[^>]*>\s*<value>([^;<]*\\Images\\icons\\png\\[^;<]+);'
    return {name: file for name, file in re.findall(pattern, resources)}


def glyph_entries(repo, resources):
    """The dark pictures of those Resources.resx names from an xbox folder: the controller glyphs that
    build_controller.py writes in Resources/Images/shared/xbox."""
    entries = []
    pattern = r'<data name="(\w+)" type="System\.Resources\.ResXFileRef[^>]*>\s*<value>[^;<]*\\Images\\(\w+)\\xbox\\(\w+\.png);'
    for name, images, file in re.findall(pattern, resources):
        if (repo / "Resources" / "Images" / images / "xbox" / "dark" / file).exists():
            entries.append((name + "_dark", f"..\\..\\Resources\\Images\\{images}\\xbox\\dark\\{file}"))
    return entries


def write_library(g2, root):
    """The library's icons under Controls/Themes/Images, and all of them in ThemeResourceManager.resx."""
    themes = root / "Controls" / "Themes"
    images = themes / "Images"
    (images / "dark").mkdir(parents=True, exist_ok=True)
    entries = []
    for key, recipe in LIBRARY_ICONS.items():
        for size in sizes_of(key):
            name = file_name(key, size)
            build(g2, recipe, size, False).save(images / name)
            build(g2, recipe, size, True).save(images / "dark" / name)
            entries.append((name[:-4], f"Images\\{name}"))
            entries.append((name[:-4] + "_dark", f"Images\\dark\\{name}"))
    # The standard header of the library's resource files, up to its last resheader.
    text = (root / "Controls" / "MessageBoxForm.resx").read_text(encoding="utf-8-sig")
    header = text[:text.index("\n", text.rindex("</resheader>")) + 1] + \
        '  <assembly alias="System.Windows.Forms" name="System.Windows.Forms, Version=4.0.0.0, ' \
        'Culture=neutral, PublicKeyToken=b77a5c561934e089" />\n'
    write_resx(themes / "ThemeResourceManager.resx", header, entries)
    return len(entries)


def write_resx(path, header, entries):
    """A resource file of the header and a file reference to each (name, path) entry, by name."""
    lines = [header.rstrip("\r\n")]
    for name, file in sorted(entries, key=lambda e: e[0].lower()):
        lines += [f'  <data name="{name}" type="System.Resources.ResXFileRef, System.Windows.Forms">',
                  f"    <value>{file};System.Drawing.Bitmap, {DRAWING}</value>",
                  "  </data>"]
    lines.append("</root>")
    text = "\r\n".join(line.replace("\r", "") for line in "\n".join(lines).split("\n")) + "\r\n"
    path.write_bytes(b"\xef\xbb\xbf" + text.encode("utf-8"))


def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--g2", required=True, help="G2 PNG folder of the standard style (holds 16x16, 24x24, ...)")
    parser.add_argument("--repo", default=str(Path(__file__).resolve().parents[2]), help="x360ce repository root")
    parser.add_argument("--core", help="the JocysCom class library's Core folder, to write its icons there too")
    args = parser.parse_args()
    g2, repo = G2(args.g2), Path(args.repo)
    if not (g2.folder / "16x16").is_dir():
        sys.exit(f"Not a G2 PNG folder: {g2.folder}")
    count = 0
    for key, (folder, recipe) in ICONS.items():
        icons = repo / "Resources" / "Images" / folder / "icons"
        (icons / "dark").mkdir(parents=True, exist_ok=True)
        for size in sizes_of(key):
            build(g2, recipe, size, False).save(icons / file_name(key, size))
            build(g2, recipe, size, True).save(icons / "dark" / file_name(key, size))
            count += 2
    print(f"{count} icons written")
    for app in ("v3", "v4"):
        print(f"App.{app}/Properties/Icons.resx: {write_icons_resx(repo, app)} entries")
    for root in [repo / "Engine" / "JocysCom"] + ([Path(args.core)] if args.core else []):
        print(f"{root}: {write_library(g2, root)} library icons")


if __name__ == "__main__":
    main()
