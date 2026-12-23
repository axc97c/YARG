"""Draws the crowd sprites of Guitar Hero 1 (PlayStation 2) for export_milo_gh1.py, from its own crowd models and moves.

Run with Blender:
  blender -b --factory-startup -P render_milo_crowd_gh1.py -- <folder with MAIN.HDR> <output .png>
"""
import os
import re
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from export_milo_gh1 import save_picture
from milo import Archive, picture
from render_milo_crowd import person, read_clip
from render_crowd import draw

# Model, head and outfit as in the game's crowd.dta; clip and hands (0 to 2) of each cell.
PEOPLE = [('male01', 0, 0, 'male01_1armpump', 0), ('male02', 4, 1, 'male02_2armpump', 0), ('female01', 1, 0, 'female01_jump_01', 1),
          ('male03', 5, 2, 'male01_jump_02', 1), ('female03', 5, 2, 'female01_2armpump', 0), ('female02', 0, 0, 'female01_clap_high', 2),
          ('male01', 3, 0, 'male01_clap_high', 2), ('female03', 3, 0, 'female01_1armpump', 1)]


def main(folder, output):
    archive = Archive(folder)
    with tempfile.TemporaryDirectory() as temporary:
        cells = []
        for i, (name, head, outfit, clip, hands) in enumerate(PEOPLE):
            model = archive.scene(f'charsys/crowd/gen/crowd_{name}.rnd_ps2')
            kind = re.sub('0', '', name)
            if outfit:
                model[f'crowd_{kind}outfit.mat'] = model[f'crowd_{kind}outfit{outfit + 1:02}.mat']

            def shown(key, mesh):
                if key.startswith('hand'):
                    return key[4] == str(hands)
                return bool(mesh.get('bones')) and (not key.endswith('_head.mesh') or f'{head + 1}_head' in key)
            clip = read_clip(archive.read(f'charsys/crowd/anims/gen/crowd_{clip}.acp'))
            cells.append(person(model, clip, shown, temporary, f'{i}', lambda texture, path: save_picture(picture(texture), path)))
        draw(cells, output)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
