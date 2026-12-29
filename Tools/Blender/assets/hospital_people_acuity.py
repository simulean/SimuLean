"""Triage colours of the hospital patients: HospitalPeople's albedo with only the pyjamas recoloured (skin, hair and
nails keep theirs), one per acuity. The pyjamas are one flat colour of the atlas, so they are picked by it.

Run from the repository root:  python -P Tools/Blender/assets/hospital_people_acuity.py  (-P: operator.py is beside it)
The materials beside the textures (HospitalPeople_Acuity<n>.mat) share the other maps of HospitalPeople."""
import os
import numpy as np
from PIL import Image

MODELS = 'Assets/SimuLean.Packs/Healthcare/Art/Models'
PYJAMAS = np.array([162, 191, 215], float)
ACUITY = {1: (208, 62, 58), 2: (238, 142, 48), 3: (240, 208, 74), 4: (84, 170, 100), 5: (62, 134, 214)}

source = Image.open(f'{MODELS}/HospitalPeople/HospitalPeople_Albedo.png')
pixels = np.array(source)
rgb = pixels[..., :3].astype(float)
# 1 on the pyjamas, fading out over the blended texels at the edge of their islands
mask = np.clip(1 - (np.abs(rgb - PYJAMAS).max(axis=2) - 6) / 14, 0, 1)[..., None]
os.makedirs(f'{MODELS}/HospitalPeopleAcuity', exist_ok=True)
for n, colour in ACUITY.items():
    out = pixels.copy()
    out[..., :3] = np.rint(rgb * (1 - mask) + np.clip(rgb + np.array(colour) - PYJAMAS, 0, 255) * mask)
    Image.fromarray(out, source.mode).save(f'{MODELS}/HospitalPeopleAcuity/HospitalPeople_Acuity{n}_Albedo.png', optimize=True)
