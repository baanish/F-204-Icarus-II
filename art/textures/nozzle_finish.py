"""Oxide, contact wear and formed relief in the dry hinge frames."""
import numpy as np
from scipy.ndimage import map_coordinates

from rasterize import smoothstep
import nozzle_trim as trim


def grain(rng, across, along):
    def band(x, y):
        return map_coordinates(rng.standard_normal((128, 128)), (across / x, along / y),
                               order=1, mode='grid-wrap')
    return .55 * band(.004, .076) + .35 * band(.014, .045) + .28 * band(.002, .003)


def finish(position, part, names, height, cavity):
    mask = np.isin(part, [i for i, name in enumerate(names, 1) if name.startswith('nozzle')])
    ids = part[mask]
    x, y, z = position[mask].T
    z = z - .37
    shroud = ids == names.index('nozzle') + 1
    seal = np.array([False] + [n.startswith('nozzle_seal_') for n in names])[ids]
    angle = np.arctan2(z, x)
    sector = np.rint(angle * 8 / np.pi - .5 * seal) + .5 * seal
    across = x * np.sin(sector * np.pi / 8) - z * np.cos(sector * np.pi / 8)
    along = (y - 7.30) / np.cos(np.deg2rad(9))
    rng = np.random.default_rng(204)
    temper, tone = rng.uniform(-1, 1, (2, len(names) + 1))[:, ids]
    brush = grain(rng, across + ids, along)
    t = along / .48
    edge = (.141 - .028 * t) * np.where(seal, .35, .5) - abs(across)
    heat = t + .105 * temper + .06 * brush + .07 * np.cos(across * 57)
    oxide = smoothstep((heat - .23) / .48)
    blue = smoothstep((heat - .48) / .36)
    soot = np.exp(-np.maximum(t, 0) * 8) * (.36 + .08 * brush)
    contact = smoothstep((.009 - edge) / .008)
    lip = smoothstep((t - .962) / .026)
    rub = np.maximum(lip, contact * .46) * np.clip(.52 + .23 * brush, .08, .8)
    rgb = [168, 143, 119] + oxide[:, None] * [-44, -36, -8] + blue[:, None] * [-17, 10, 27]
    rgb *= (1 + .08 * tone + .115 * brush - soot - .23 * seal)[:, None]
    rgb += rub[:, None] * ([193, 184, 170] - rgb)
    gloss = .46 + .045 * tone + .067 * brush - .18 * soot + .19 * rub
    # Swaged channels stiffen the sheet beside its central spine. The root
    # doubler is spot welded either side of the clevis, not through the seals.
    channel = np.exp(-((edge - .021) / .006) ** 2) * smoothstep((t - .13) / .08) * smoothstep((.93 - t) / .08)
    weld = np.exp(-((abs(across) - .025) ** 2 + np.minimum((along - .09) ** 2, (along - .128) ** 2)) / .005 ** 2)
    forming = np.where(seal, .065 * contact, .26 * channel - .14 * weld)
    relief = forming + .022 * brush + .06 * rub
    shadow = 1 - .17 * soot - .09 * weld * ~seal
    u = .385 * angle[shroud]
    v = y[shroud] - 7.2
    grain_ring = grain(rng, u, v)
    root = np.exp(-((v - .085) / .029) ** 2)
    rgb[shroud] = [123, 117, 113] * (1 + .12 * grain_ring - .32 * root)[:, None]
    gloss[shroud] = .49 + .07 * grain_ring - .08 * root
    relief[shroud] = .022 * grain_ring + .12 * np.exp(-((v - .043) / .005) ** 2)
    shadow[shroud] = 1 - .18 * root
    rows, cols = np.nonzero(mask)
    for strip in (trim.LINER, trim.DUCT, trim.STEEL, trim.HOT):
        i, j = cols - strip[0], rows - strip[1]
        area = (i >= 0) & (i < trim.WIDTH) & (j >= 0) & (j < trim.LENGTH)
        if area.sum() != trim.WIDTH * trim.LENGTH or not np.all(shroud[area] & (y[area] < 7.18)):
            raise ValueError('Nozzle trim is no longer under the tail')
        a, b = i[area] + .5, j[area] + .5
        g = grain(rng, a / 300, b / 300)
        shade = 1 + .14 * g
        gloss[area] = .41 + .075 * g
        relief[area] = .024 * g
        shadow[area] = 1
        if strip == trim.LINER:
            ash = smoothstep((b - 22 + 17 * g) / 123)
            rgb[area] = ([80, 70, 66] + ash[:, None] * [92, 82, 67]) * shade[:, None]
            shadow[area] = .42 + .52 * ash
        elif strip == trim.DUCT:
            rib = np.sin((b - 8) * np.pi / 9)
            slots = np.exp(-((b - 128) / 1.5) ** 2) * smoothstep(3 * np.cos(a * np.pi / 5))
            relief[area] += .36 * rib - .24 * slots
            rgb[area] = [116, 104, 92] * (shade + .15 * rib - .42 * slots)[:, None]
            shadow[area] = .45 + .30 * (b / 160) + .10 * rib
        elif strip == trim.STEEL:
            polish = smoothstep((b - 58) / 16) + smoothstep((b - 104) / 10)
            rgb[area] = ([106, 101, 96] + polish[:, None] * [45, 47, 49]) * shade[:, None]
            gloss[area] += .16 * polish
        else:
            rgb[area] = [158, 136, 112] * (shade + .26 * smoothstep((b - 63) / 16))[:, None]
            shadow[area] = .86
    height[mask] = relief
    cavity[mask] = shadow
    return mask, rgb / 255, gloss
