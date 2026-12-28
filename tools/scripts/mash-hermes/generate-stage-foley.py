"""Render the desktop's short, original contact sounds. No recordings or music.

The three existing prop samples are separate and are never overwritten.
Run without arguments to verify the checked-in WAVs, or --write to create
missing files. Rendered 44.1 kHz mono PCM is the only runtime input.
"""
import argparse
from io import BytesIO
from pathlib import Path
import wave

import numpy as np


RATE = 44100
DEST = Path(__file__).resolve().parents[3] / "src/FgoPet.App/Stage/Web/shared-r4/sfx"


def render(name, duration, seed, rms):
    rng = np.random.default_rng(seed)
    t = np.arange(round(duration * RATE / 1000)) / RATE
    x = np.zeros_like(t)

    def noise(lo, hi):
        # Soft band edges keep close microphone textures out of the treble.
        spectrum = np.fft.rfft(rng.standard_normal(len(t)))
        f = np.fft.rfftfreq(len(t), 1 / RATE)
        band = (1 - np.exp(-(f / lo)**2)) * np.exp(-(f / hi)**2)
        signal = np.fft.irfft(spectrum * band, n=len(t))
        return signal / signal.std()

    def brush(at, length, lo, hi, gain):
        u = np.clip((1000*t-at)/length, 0, 1)
        x[:] += gain * np.sin(np.pi*u)**1.8 * noise(lo, hi)

    def tap(at, size, gain):
        # A short broadband transient followed by three damped body modes.
        u = np.maximum(0, t - at / 1000)
        rise = 1 - np.exp(-u / .0009)
        x[:] += gain * rise * np.exp(-u/.006) * noise(450, 3900)
        for ratio, decay, strength in ((1, .024, 1.35), (2.13, .016, .65), (4.71, .009, .24)):
            x[:] += gain * strength * rise * np.exp(-u/decay) * np.sin(
                2*np.pi*size*ratio*(u + .001*(1-np.exp(-u/.009))))

    if name in ("hair-brush", "sleeve"):
        soft = name == "hair-brush"
        brush(0, 130, 190, 1400 if soft else 1000, .7)
        brush(42, 128, 830, 4100 if soft else 2600, .38)
        for offset in rng.uniform(18, 125, 10):
            brush(offset, 23, 1300, 4800, .12)
    elif name in ("paper-grip", "paper-fold", "paper-tear"):
        brush(0, duration, 430, 3300, .4)
        if name == "paper-grip":
            tap(3, 540, .48)
            brush(8, 55, 1700, 6200, .55)
            brush(45, 64, 840, 3900, .55)
        elif name == "paper-fold":
            brush(0, 104, 540, 4900, .53)
            brush(68, 95, 890, 4400, .65)
            tap(122, 390, .62)
        else:
            for offset in np.cumsum(rng.uniform(4, 14, 20)):
                brush(offset, 14, 1000, 5900, rng.uniform(.35, 1.1))
    elif name in ("drawer-open", "drawer-close"):
        opening = name == "drawer-open"
        tap(2, 315 if opening else 196, .56 if opening else .23)
        brush(1, 177, 98, 750, .35)
        brush(18, 147, 580, 1750, .15)
        tap(174, 242 if opening else 143, .67 if opening else 1)
        tap(198, 375, .23)
    elif name == "shoe-land":
        tap(2, 163, .98)
        brush(0, 76, 77, 760, .51)
        tap(41, 218, .67)
        brush(31, 115, 260, 1230, .18)
    elif name == "book-cover":
        brush(0, 112, 80, 1000, .38)
        tap(46, 193, .93)
        brush(67, 90, 780, 3050, .27)
    elif name == "eraser":
        brush(1, 68, 320, 1820, .78)
        brush(64, 85, 290, 2100, .63)
    elif name == "clip-snap":
        tap(2, 681, .71)
        tap(28, 918, .8)
        tap(51, 395, .33)
    elif name == "stamp":
        tap(2, 207, .85)
        brush(1, 61, 227, 2200, .53)
        tap(66, 531, .33)
    else:
        raise ValueError(name)

    x -= x.mean()
    x *= np.clip(np.minimum(t/.001, (t[-1]-t)/.012), 0, 1)
    x *= min(10**(rms/20)/x.std(), .177/max(abs(x)))
    samples = np.rint(x*32767).astype("<i2")
    output = BytesIO()
    with wave.open(output, "wb") as stream:
        stream.setparams((1, 2, RATE, 0, "NONE", ""))
        stream.writeframes(samples.tobytes())
    return output.getvalue()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true")
    args = parser.parse_args()
    for spec in [
        ("hair-brush", 176, 11, -36), ("sleeve", 180, 13, -34),
        ("paper-grip", 116, 17, -32), ("paper-fold", 186, 19, -33),
        ("paper-tear", 199, 23, -33), ("drawer-open", 245, 29, -32),
        ("drawer-close", 245, 31, -31), ("shoe-land", 166, 37, -30),
        ("book-cover", 164, 41, -32), ("eraser", 154, 43, -34),
        ("clip-snap", 121, 47, -33), ("stamp", 134, 53, -33)
    ]:
        file = DEST / (spec[0] + ".wav")
        data = render(*spec)
        if args.write and not file.exists():
            with file.open("xb") as out:
                out.write(data)
        if not file.is_file() or data != file.read_bytes():
            raise ValueError(f"Missing or different asset: {file.name}")
        print(file.name, len(data))
