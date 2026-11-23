"""Rebuild the approved dragon portrait icon. Requires Pillow only at build-time.
icon-source.png is a lossless crop (144,148,424,428) of the existing
inputs/motion60/decode-alpha.png: same idle character as pet.png.
No generated artwork, no changes to the animation frames.
"""
from pathlib import Path
from PIL import Image, ImageDraw
import io
import struct

ROOT = Path(__file__).resolve().parent
SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256)


def main():
    source = Image.open(ROOT / 'icon-source.png').convert('RGBA')
    source.resize((256, 256), Image.Resampling.LANCZOS).save(ROOT / 'pet-icon.png')
    frames = []
    for size in SIZES:
        image = source.resize((size, size), Image.Resampling.LANCZOS)
        output = io.BytesIO()
        if size == 256:
            image.save(output, format='PNG')
            payload = output.getvalue()
        else:
            # Uncompressed 32-bit DIB with AND mask for older icon readers/WPF.
            rgba = image.tobytes()
            pixels = bytearray()
            mask = bytearray()
            stride = ((size + 31) // 32) * 4
            for y in reversed(range(size)):
                row = bytearray(stride)
                for x in range(size):
                    r, g, b, a = rgba[(y * size + x) * 4:(y * size + x + 1) * 4]
                    pixels.extend((b, g, r, a))
                    if a == 0:
                        row[x // 8] |= 1 << (7 - x % 8)
                mask.extend(row)
            header = struct.pack('<IiiHHIIiiII', 40, size, size * 2, 1, 32,
                                 0, len(pixels) + len(mask), 0, 0, 0, 0)
            payload = header + pixels + mask
        frames.append((size, payload))
    offset = 6 + 16 * len(frames)
    directory = bytearray(struct.pack('<HHH', 0, 1, len(frames)))
    for size, payload in frames:
        directory.extend(struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0,
                                     1, 32, len(payload), offset))
        offset += len(payload)
    (ROOT / 'pet.ico').write_bytes(directory + b''.join(p for _, p in frames))

    # Actual pixel sizes shown on both light and dark backgrounds.
    preview = Image.new('RGB', (840, 400), '#eef1f7')
    draw = ImageDraw.Draw(preview)
    draw.rectangle((420, 0, 839, 399), fill='#252633')
    for origin, color in ((0, '#344054'), (420, '#eef1f7')):
        draw.text((origin + 20, 15), 'DRAGON PORTRAIT / light' if origin == 0 else 'DRAGON PORTRAIT / dark', fill=color)
        preview.paste(source.resize((192, 192), Image.Resampling.LANCZOS),
                      (origin + 114, 48), source.resize((192, 192), Image.Resampling.LANCZOS))
        x = origin + 20
        for size in (16, 24, 32, 48, 64, 128):
            icon = source.resize((size, size), Image.Resampling.LANCZOS)
            preview.paste(icon, (x, 252 + (128 - size) // 2), icon)
            draw.text((x, 383), str(size), fill=color)
            x += size + 10
    preview.save(ROOT / 'icon-preview.png')
    # Verify directory structure and every saved frame.
    with Image.open(ROOT / 'pet.ico') as icon:
        assert icon.ico.sizes() == {(s, s) for s in SIZES}
        for size in SIZES:
            frame = icon.ico.getimage((size, size)).convert('RGBA')
            assert frame.getextrema()[3][0] == 0
            assert frame.getextrema()[3][1] == 255
    print('Icon verified:', ', '.join(map(str, SIZES)))


if __name__ == '__main__':
    main()
