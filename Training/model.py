"""Tag vectors and the autoencoder. Importing this file does not train a model."""
import json
import unicodedata
from pathlib import Path

import numpy as np
import torch
from torch import nn

ROOT = Path(__file__).resolve().parent


def config():
    return json.loads((ROOT / 'config.json').read_text(encoding='utf-8'))


def normalise(value):
    return ' '.join(unicodedata.normalize('NFKC', str(value)).casefold().split())


def save_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + '.tmp')
    temporary.write_text(json.dumps(value, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    temporary.replace(path)


def clean_tags(tags, artist, settings):
    """Keep measured tags, merge explicit aliases, and remove configured noise."""
    result = {}
    blocked = set(settings['blocked_tags']) | {normalise(artist)}
    for item in tags:
        name = normalise(item.get('name', ''))
        name = settings['tag_aliases'].get(name, name)
        try:
            weight = float(item.get('count', item.get('weight', 0)))
        except (ValueError, TypeError):
            continue
        if name not in blocked and any(c.isalpha() for c in name) and np.isfinite(weight) and weight > 0:
            result[name] = max(result.get(name, 0), weight)
    maximum = max(result.values(), default=1)
    return {name: weight / maximum for name, weight in result.items()}


def vector(tags, vocabulary):
    return np.array([tags.get(name, 0) for name in vocabulary], dtype=np.float32)


class AutoEncoder(nn.Module):
    def __init__(self, tag_count, latent=128):
        super().__init__()
        self.encoder = nn.Sequential(
            nn.Linear(tag_count, 512), nn.ReLU(),
            nn.Linear(512, 256), nn.ReLU(), nn.Linear(256, latent),
        )
        self.decoder = nn.Sequential(
            nn.Linear(latent, 256), nn.ReLU(),
            nn.Linear(256, 512), nn.ReLU(), nn.Linear(512, tag_count),
        )

    def forward(self, values):
        return self.decoder(self.encoder(values))
