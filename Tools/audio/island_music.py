#!/usr/bin/env python3
"""무인도 배경음악 여섯 곡을 악보(아래 코드)에서 만든다. 가락과 화음은 이 게임을 위해 새로 쓴 것이다.

    python3 Tools/audio/island_music.py [이름 ...]
    필요: numpy, scipy, mido, pyloudnorm, ffmpeg, fluidsynth, FluidR3_GM.sf2(MIT, 우분투 fluid-soundfont-gm)

곡마다 같은 다섯 음 동기(라-시-레-미-레)를 다른 빠르기와 악기로 쓴다. 음원 파일은 게임에 넣지 않고 렌더링한 소리만 넣는다.
"""
import os
import subprocess
import sys
import tempfile

import mido
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, fftconvolve, sosfiltfilt

from island_ambience import SR, save

SF2 = os.environ.get("SF2", "/usr/share/sounds/sf2/FluidR3_GM.sf2")
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Audio/Music")
STEP = {"C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11}


def p(name):
    """'F#4' → 미디 음 번호."""
    k = STEP[name[0]] + name.count("#") - name[1:].count("b")
    return k + 12 * (int(name[-1]) + 1)


class Part:
    """악기 하나. 박자 단위로 음을 적고 오디오로 렌더링한다."""

    def __init__(self, song, program, pan=0.0, gain=0.0, wet=0.3, drum=False, low=None, high=None, human=0.012):
        self.song, self.program, self.pan, self.gain, self.wet = song, program, pan, gain, wet
        self.drum, self.low, self.high, self.human = drum, low, high, human
        self.events = []
        song.parts.append(self)

    def note(self, beat, dur, pitch, vel=70, bend=0.0):
        """bend: 시작할 때 이만큼(반음) 아래에서 밀어 올린다."""
        rng = self.song.rng
        sec = 60 / self.song.bpm
        start = max(0.0, beat * sec + rng.normal(0, self.human))
        vel = int(np.clip(vel + rng.normal(0, 4), 8, 122))
        n = p(pitch) if isinstance(pitch, str) else pitch
        if bend:
            for k in range(9):
                self.events.append((start + k * .02, 0, "pitchwheel", int(-bend / 2 * 8191 * (1 - k / 8))))
        self.events.append((start, 2, "on", n, vel))
        self.events.append((start + max(.05, dur * sec * .97), 1, "off", n, 0))

    def line(self, beat, text, vel=70, bend=0.0):
        """'A4:1 B4:.5 -:1' 형식의 가락. '-'는 쉼표."""
        for tok in text.split():
            n, d = tok.split(":")
            d = float(d)
            if n != "-":
                self.note(beat, d, n, vel, bend if d >= 1 else 0)
            beat += d

    def swell(self, beat, dur, lo, hi):
        """음량을 lo→hi→lo로 부풀린다(현악기, 목소리)."""
        sec = 60 / self.song.bpm
        for k in range(25):
            v = lo + (hi - lo) * np.sin(np.pi * k / 24)
            self.events.append(((beat + dur * k / 24) * sec, 0, "cc", int(v)))

    def render(self, length):
        mid = mido.MidiFile(ticks_per_beat=1000)
        tr = mido.MidiTrack()
        mid.tracks.append(tr)
        ch = 9 if self.drum else 0
        tr.append(mido.MetaMessage("set_tempo", tempo=1000000))
        tr.append(mido.Message("program_change", channel=ch, program=self.program))
        last = 0
        for e in sorted(self.events, key=lambda e: (e[0], e[1])):
            now = int(e[0] * 1000)
            dt, last = now - last, now
            if e[2] in ("on", "off"):
                tr.append(mido.Message("note_" + e[2], channel=ch, note=e[3], velocity=e[4], time=dt))
            elif e[2] == "cc":
                tr.append(mido.Message("control_change", channel=ch, control=11, value=e[3], time=dt))
            else:
                tr.append(mido.Message("pitchwheel", channel=ch, pitch=e[3], time=dt))
        with tempfile.TemporaryDirectory() as d:
            mid.save(d + "/a.mid")
            subprocess.run(["fluidsynth", "-ni", "-q", "-R", "0", "-C", "0", "-g", "0.6", "-r", str(SR), "-O", "s16",
                            "-F", d + "/a.wav", SF2, d + "/a.mid"], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            x = wavfile.read(d + "/a.wav")[1].T / 32768.0
        n = int(length * SR)
        x = np.pad(x, ((0, 0), (0, max(0, n - x.shape[1]))))[:, :n]
        if self.low:
            x = sosfiltfilt(butter(1, self.low, "low", fs=SR, output="sos"), x)
        if self.high:
            x = sosfiltfilt(butter(1, self.high, "high", fs=SR, output="sos"), x)
        a = (self.pan + 1) * np.pi / 4
        return x * (np.array([[np.cos(a)], [np.sin(a)]]) * np.sqrt(2)) * 10 ** (self.gain / 20)


class Song:
    def __init__(self, name, bpm, bars, tail=6.0, room=2.4, loop=False):
        self.name, self.bpm, self.bars, self.tail, self.room, self.loop = name, bpm, bars, tail, room, loop
        self.rng = np.random.default_rng([ord(c) for c in name])
        self.parts = []

    def render(self):
        body = self.bars * 4 * 60 / self.bpm
        length = body + self.tail
        dry = np.zeros((2, int(length * SR)))
        send = np.zeros_like(dry)
        for part in self.parts:
            x = part.render(length)
            dry += x
            send += x * part.wet
        # 잔향: 0.02초 뒤에 시작해 어두워지며 사라지는 넓은 공간
        m = int(self.room * 1.3 * SR)
        t = np.arange(m) / SR
        out = dry
        for c in range(2):
            raw = self.rng.standard_normal(m)
            dark = sosfiltfilt(butter(1, 1800, "low", fs=SR, output="sos"), raw) * 2
            ir = (raw * 10 ** (-3 * t / (self.room * .45)) + dark * 10 ** (-3 * t / self.room)) * np.clip(t / .025, 0, 1)
            ir /= np.sqrt(np.sum(ir ** 2))
            out[c] += fftconvolve(send[c], ir)[:out.shape[1]]
        n = int(round(body * SR))
        if self.loop:  # 남은 울림을 앞으로 감아 더하면 이음매 없이 반복된다
            head = out[:, :n].copy()
            rest = out[:, n:]
            head[:, :rest.shape[1]] += rest
            return head
        k = int(3.0 * SR)
        out[:, -k:] *= np.cos(np.linspace(0, np.pi / 2, k)) ** 2
        return out


def arpeggio(part, beat, tones, order, step, vel, ring=1.6):
    for i, k in enumerate(order):
        accent = 8 if i % 4 == 0 else 0
        part.note(beat + i * step, step * ring if k else step * 4, tones[k], vel + accent)


def pad(part, beat, dur, tones, vel=60, lo=45, hi=100):
    for n in tones:
        part.note(beat, dur, n, vel)
    part.swell(beat, dur, lo, hi)


def shore():
    """낮: 해변의 아침. 나일론 기타 분산화음 위로 팬플루트와 마림바."""
    s = Song("BGM_IslandShore", 78, 36)
    gt = Part(s, 24, -.2, 0, .25)
    ma = Part(s, 12, .4, 7, .4)
    fl = Part(s, 75, .12, -3, .5, low=6000)
    st = Part(s, 49, 0, -3, .5, low=3500, human=0)
    bs = Part(s, 32, 0, 3, .1)
    D, G, Bm, A = (["D3", "A3", "D4", "E4", "F#4"], ["G2", "D3", "B3", "D4", "F#4"],
                   ["B2", "F#3", "B3", "D4", "F#4"], ["A2", "E3", "A3", "D4", "E4"])
    Em, Fs, A7 = ["E3", "B3", "D4", "G4", "B4"], ["F#2", "D3", "A3", "D4", "F#4"], ["A2", "E3", "A3", "C#4", "E4"]
    A1 = [D, D, G, G, Bm, A, G, A7]
    B1 = [Em, G, Fs, A7, Em, G, A, A7]
    bars = [D, D, G, G] + A1 + A1 + B1 + [D, D, G, G, G, A, D, D]
    for b, ch in enumerate(bars):
        order = [0, 1, 2, 3, 4, 3, 2, 1] if b % 2 == 0 else [0, 2, 3, 4, 2, 3, 1, 2]
        if b == 35:
            for i, n in enumerate(ch):
                gt.note(b * 4 + i * .06, 4, n, 58)
        else:
            arpeggio(gt, b * 4, ch, order, .5, 56 if b < 4 or b > 31 else 62)
        if 4 <= b < 34:
            bs.note(b * 4, 2.8, p(ch[0]) - 12 if p(ch[0]) > 47 else p(ch[0]), 54)
        if b >= 4:
            pad(st, b * 4, 4, [ch[1], ch[2], ch[4]], 50, 55, 85 if b < 20 else 105)
    # 동기: 라-시-레-미-레
    fl.line(48, "A4:1 B4:.5 D5:2.5 E5:1 D5:3 B4:1 A4:.5 B4:2.5 D5:1 B4:3 "
                "F#4:1 A4:.5 B4:2.5 A4:1 E4:3 D5:1 B4:.5 A4:2.5 B4:.5 A4:3.5", 66, .4)
    fl.line(80, "G4:1.5 A4:.5 B4:2 D5:1.5 B4:.5 A4:2 F#5:1.5 E5:.5 D5:2 C#5:1 E5:3 "
                "E5:1.5 D5:.5 B4:2 D5:1.5 B4:.5 A4:2 A4:1 B4:1 D5:2 E5:4", 72, .4)
    fl.line(112, "A4:1 B4:.5 D5:2.5 E5:1 D5:3 -:8 B4:1 A4:.5 D5:4", 56, .4)
    for b in (4, 6, 8, 10, 21, 23, 25, 27, 29, 31):
        for i, n in enumerate(self_pick(s, ["D5", "E5", "F#5", "A5", "B5"], 4)):
            ma.note(b * 4 + 2 + i * .5, .5, n, 48 - i * 3)
    for b in range(12, 20):
        ma.note(b * 4 + 1.5, .5, bars[b][2], 44)
        ma.note(b * 4 + 3.5, .5, bars[b][4], 42)
    return s


def self_pick(s, scale, n):
    i = int(s.rng.integers(0, len(scale)))
    out = []
    for _ in range(n):
        out.append(scale[i])
        i = int(np.clip(i + s.rng.choice([-1, -1, 1, 1, 2]), 0, len(scale) - 1))
    return out


def jungle():
    """낮: 숲길. 마림바 되풀이 무늬, 손북, 칼림바와 플루트의 주고받기."""
    s = Song("BGM_JungleTrail", 98, 40, room=1.8)
    ma = Part(s, 12, -.3, 0, .28)
    ka = Part(s, 108, .4, 5, .4)
    fl = Part(s, 73, .1, -4, .5, low=5000)
    bs = Part(s, 32, 0, -3, .08)
    dr = Part(s, 0, .15, 4, .25, drum=True)
    st = Part(s, 49, 0, -3, .5, low=3000, human=0)
    ch = {"Am": ["A3", "E4", "G4", "C5"], "D": ["A3", "D4", "F#4", "C5"], "Em": ["G3", "B3", "E4", "D5"], "G": ["G3", "D4", "G4", "B4"]}
    root = {"Am": "A2", "D": "D2", "Em": "E2", "G": "G2"}
    prog = (["Am", "Am", "D", "D"] * 3 + ["Em", "G", "D", "Am"] * 2 + ["Am", "Am", "D", "D"] * 2 + ["Em", "G", "D", "Am"] * 2 + ["Am", "D", "Am", "Am"])
    hits = [(0, 0), (.75, 2), (1.5, 1), (2, 3), (2.75, 2), (3.5, 1)]
    for b, c in enumerate(prog):
        for t, k in hits:
            ma.note(b * 4 + t, .5, ch[c][k], 62 + (8 if t == 0 else 0))
        if b >= 4:
            bs.line(b * 4, "%s:1.5 -:.5 %s:.5 -:1.5" % (root[c], root[c]), 60)
        if 8 <= b < 38:
            pad(st, b * 4, 4, [ch[c][1], ch[c][2]], 46, 50, 85)
        if b >= 2 and b < 38:  # 셰이커(82), 봉고(60·61), 콩가(64)
            for i in range(8):
                dr.note(b * 4 + i * .5, .2, 82, 50 if i % 2 else 34)
        if 6 <= b < 38:
            for t, k, v in ((0, 64, 62), (1.5, 61, 44), (2, 60, 54), (3, 61, 46), (3.5, 60, 50)):
                if s.rng.random() < .9:
                    dr.note(b * 4 + t, .2, k, v)
    for b in (4, 6, 10, 20, 22, 26, 36):
        for i, n in enumerate(self_pick(s, ["A4", "C5", "D5", "E5", "G5"], 5)):
            ka.note(b * 4 + [0, .75, 1.5, 2.5, 3][i], 1.2, n, 66)
    fl.line(32, "E4:1 F#4:.5 A4:2.5 B4:1 A4:3 -:2 A4:1 C5:1 B4:1.5 A4:.5 F#4:2", 64, .3)
    fl.line(48, "B4:1.5 A4:.5 G4:2 B4:1 D5:3 C5:1.5 A4:.5 F#4:2 A4:4 B4:1.5 D5:.5 E5:2 D5:1 B4:3 A4:1 F#4:1 D4:2 E4:4", 68, .3)
    fl.line(112, "B4:1.5 A4:.5 G4:2 B4:1 D5:3 E5:1.5 D5:.5 C5:2 A4:4 B4:1.5 D5:.5 E5:2 G5:1 E5:3 D5:1 C5:1 A4:2 A4:5", 72, .3)
    ka.line(144, "E5:1 F#5:.5 A5:2.5 B5:1 A5:3 E5:1 A4:4", 58)
    return s


def dusk():
    """해질녘과 새벽: 하프와 첼로, 수평선을 보는 느린 노래."""
    s = Song("BGM_HorizonDusk", 66, 26, tail=7, room=3.0)
    hp = Part(s, 46, -.3, 0, .4)
    gt = Part(s, 24, .3, 4, .3)
    vc = Part(s, 42, .1, -4, .45, low=3500)
    st = Part(s, 49, 0, -4, .5, low=3200, human=0)
    fl = Part(s, 75, -.1, -6, .6, low=5000)
    G, Cl, Em, D = ["G2", "D3", "G3", "A3", "B3", "D4"], ["C3", "G3", "B3", "D4", "E4", "G4"], ["E2", "B2", "G3", "B3", "D4", "E4"], ["D3", "A3", "C4", "E4", "F#4", "A4"]
    Am, Bm = ["A2", "E3", "G3", "C4", "E4", "G4"], ["B2", "F#3", "A3", "D4", "F#4", "A4"]
    prog = [G, Cl, G, Cl, G, Bm, Cl, D, Em, Cl, Am, D, G, Bm, Cl, D, Em, Bm, Cl, G, Am, D, Cl, D, G, G]
    for b, ch in enumerate(prog):
        if b < 25:
            arpeggio(hp, b * 4, ch, [0, 1, 2, 3, 4, 5, 4, 2], .5, 54, 2.5)
        else:
            for i, n in enumerate(ch):
                hp.note(b * 4 + i * .12, 5, n, 50)
        if b >= 2:
            pad(st, b * 4, 4, [ch[1], ch[3], ch[4]], 52, 50, 100)
        if 12 <= b < 24:
            gt.note(b * 4 + 1, 2, ch[4], 46)
            gt.note(b * 4 + 2.5, 1.5, ch[5], 46)
    vc.line(16, "D3:1 E3:.5 G3:2.5 A3:1 F#3:3 E3:1.5 G3:.5 B3:2 A3:4 B3:1.5 G3:.5 E3:2 G3:4 C4:1.5 B3:.5 G3:2 F#3:2 A3:2", 74, .3)
    vc.line(48, "D3:1 E3:.5 G3:2.5 A3:1 F#3:3 E3:1.5 G3:.5 C4:2 A3:4 G3:4 F#3:4 E3:4 D3:4", 66, .3)
    fl.line(64, "D5:1 E5:.5 G5:2.5 F#5:1 D5:3 E5:1.5 D5:.5 B4:2 D5:4 C5:1.5 B4:.5 G4:2 A4:4 B4:1 G4:3 A4:4 G4:5", 60, .4)
    return s


def night():
    """밤: 별빛 아래. 칼림바 몇 음과 따뜻한 화음, 멀리 부는 대나무 피리."""
    s = Song("BGM_StarlitNight", 58, 24, tail=8, room=3.6)
    ka = Part(s, 108, -.25, 5, .6)
    pd = Part(s, 89, 0, -5, .4, low=1800, human=0)
    sh = Part(s, 77, .3, -7, .8, low=4200)
    ch = Part(s, 52, 0, -2, .7, low=2200, human=0)
    gt = Part(s, 24, .2, -4, .4)
    Am, F, C, G, Dm, E = (["A2", "E3", "C4", "B4"], ["F2", "C3", "A3", "G4"], ["C3", "G3", "E4", "D5"],
                          ["G2", "D3", "B3", "A4"], ["D3", "A3", "F4", "E5"], ["E2", "B2", "G3", "D4"])
    prog = [Am, Am, F, F, C, G, Am, Am, Am, F, C, G, Dm, Am, F, E, Am, F, C, G, F, F, Am, Am]
    scale = ["A4", "C5", "D5", "E5", "G5", "A5"]
    for b, c in enumerate(prog):
        pad(pd, b * 4, 4.2, [c[0], c[1], c[2]], 60, 65, 100)
        if b >= 8:
            pad(ch, b * 4, 4, [c[1], c[2]], 50, 35, 85)
        gt.note(b * 4, 3.5, c[0], 48)
        gt.note(b * 4 + 1, 3, c[1], 40)
        gt.note(b * 4 + 2, 2, c[2], 40)
        if b % 4 != 3:
            for t, n in zip((0, .5, 1.5, 2.5), self_pick(s, scale, int(s.rng.integers(2, 5)))):
                ka.note(b * 4 + t + (1 if b % 2 else 0), 2, n, 54)
    sh.line(32, "E4:1 G4:.5 A4:4.5 C5:1 B4:1 G4:5 -:2 D5:1.5 C5:.5 A4:4 -:3 E4:1 G4:.5 A4:6", 62, .8)
    sh.line(72, "C5:1.5 B4:.5 G4:4 -:2 A4:1 G4:.5 E4:5", 54, .8)
    ka.line(88, "E5:1 G5:.5 A5:2.5 G5:1 E5:1.5 A4:5", 50)
    return s


def storm():
    """폭풍과 큰비: 낮은 현의 떨림, 먼 북소리, 흔들리는 피리."""
    s = Song("BGM_StormFront", 72, 28, tail=6, room=2.8)
    tr = Part(s, 44, -.2, -2, .4, low=2600, human=0)
    lo = Part(s, 43, .1, -3, .25, low=1500, human=0)
    tk = Part(s, 116, 0, -1, .5, low=2500)
    sh = Part(s, 77, .25, -6, .8, low=4200)
    vc = Part(s, 42, .2, -6, .4, low=3000)
    Dm, Bb, Gm, A = ("D2", ["D3", "A3", "D4"]), ("A#1", ["D3", "F3", "A#3"]), ("G1", ["D3", "G3", "A#3"]), ("A1", ["C#3", "E3", "A3"])
    prog = [Dm] * 4 + [Dm, Bb, Gm, A] * 2 + [Bb, Bb, Gm, Gm, Bb, Gm, A, A] + [Dm, Bb, Gm, A, Dm, Bb, Dm, Dm]
    for b, (r, t) in enumerate(prog):
        lo.note(b * 4, 4, p(r) + (12 if p(r) < 28 else 0), 66)
        lo.swell(b * 4, 4, 70, 100)
        pad(tr, b * 4, 4, t, 58, 30 if b < 4 else 50, 75 if b < 12 or b > 23 else 112)
        n = 1 if b < 4 or b > 25 else 3 if 12 <= b < 20 else 2
        for t0, v in [(0, 84), (2.5, 58), (3.25, 66)][:n]:
            tk.note(b * 4 + t0, 1, "D2" if t0 == 0 else "A2", v)
        if 12 <= b < 20:
            for i in range(4):
                tk.note(b * 4 + 1 + i * .25, .3, "D3", 34 + i * 5)
    sh.line(16, "A4:1.5 G4:.5 F4:2 D4:4 F4:1 G4:3 E4:4", 66, 1.0)
    vc.line(48, "D3:1 F3:.5 A3:2.5 A#3:1 A3:3 G3:1.5 F3:.5 D3:2 G3:4 A#3:1.5 A3:.5 F3:2 G3:4 E3:4 C#3:4", 80, .3)
    sh.line(80, "D5:1.5 C5:.5 A4:2 A#4:1 A4:3 G4:1.5 F4:.5 D4:2 E4:4 D4:8", 62, 1.0)
    return s


def danger():
    """곰이나 보스와 맞설 때. 끊기지 않고 되풀이된다."""
    s = Song("BGM_Danger", 128, 24, tail=4, room=1.4, loop=True)
    tk = Part(s, 116, 0, 0, .3, low=3500, human=.006)
    dr = Part(s, 0, .3, 8, .2, drum=True, human=.006)
    pz = Part(s, 45, -.25, 0, .2, human=.006)
    lo = Part(s, 43, 0, -2, .15, low=1800, human=0)
    tr = Part(s, 44, .2, 3, .35, low=3200, human=0)
    ma = Part(s, 12, .35, -3, .25, human=.006)
    roots = ["D2"] * 4 + ["D2", "D2", "D#2", "D2"] + ["F2", "F2", "D#2", "D2"] * 2 + ["G2", "F2", "D#2", "D#2", "D2", "D2", "D#2", "C2"]
    for b, r in enumerate(roots):
        n = p(r)
        for t, v in ((0, 104), (1.5, 78), (2, 60), (3, 88), (3.5, 64)):
            tk.note(b * 4 + t, .5, "D2" if v > 80 else "G2", v)
        if b % 4 == 3:
            for i in range(4):
                tk.note(b * 4 + 3 + i * .25, .3, "C3", 62 + i * 10)
        for i, k in enumerate([0, 0, 12, 0, 0, 7, 0, 1 if b % 2 else 10]):
            pz.note(b * 4 + i * .5, .4, n + 12 + k, 84 if i % 3 == 0 else 66)
        lo.note(b * 4, 3.9, n if n > 27 else n + 12, 72)
        if b >= 4:
            for i in range(16):
                dr.note(b * 4 + i * .25, .1, 82, 58 if i % 4 == 0 else 32)
            pad(tr, b * 4, 4, [n + 24, n + 31], 60, 45, 105)
        if 8 <= b < 20:
            for i, k in enumerate([0, 3, 7, 3, 8, 7, 3, 1]):
                ma.note(b * 4 + i * .5, .4, n + 36 + k, 64)
    return s


# 이름: (곡, 목표 음량 LUFS)
SONGS = {"shore": (shore, -20), "jungle": (jungle, -20), "dusk": (dusk, -20.5), "night": (night, -22), "storm": (storm, -20), "danger": (danger, -18)}

if __name__ == "__main__":
    for name in sys.argv[1:] or SONGS:
        make, lufs = SONGS[name]
        song = make()
        save(os.path.join(OUT, song.name + ".ogg"), song.render(), lufs, quality="5")
