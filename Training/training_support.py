"""Data, evaluation, checkpoints and CLI for the short train.py. Copy beside model.py, then run in VS Code.

Train:       python train.py --run base128
Resume:      python train.py --run base128 --resume
Final test:  python train.py --run base128 --test-only

Training compares train/validation only. --test-only evaluates the selected run
and exports the files consumed by app.py. No chat logs or web APIs are used.
"""
import argparse
import ast
from collections import Counter
import copy
from datetime import datetime, timezone
import hashlib
from importlib.metadata import version
import json
import math
from pathlib import Path
import platform
import random
import re
import sys
import time

import matplotlib
matplotlib.use('Agg')
from matplotlib import font_manager
import matplotlib.pyplot as plt
import numpy as np
import torch
from torch import nn

from model import ROOT, AutoEncoder, config, normalise, save_json, vector

TOP_K = 5
DEFAULTS = dict(latent=128, seed=42, epochs=100, patience=10, batch_size=64,
                learning_rate=.001, batch_mode='mini', optimizer='adam', loss='bce',
                weight_decay=0., scheduler='none', lr_step=10, lr_gamma=.5,
                min_delta=1e-6, threads=4, selection_metric='loss', checkpoint_every=1)


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, ensure_ascii=False).encode()).hexdigest()


def model_signature():
    # Comments/formatting may change without invalidating a checkpoint.
    tree = ast.parse((ROOT / 'model.py').read_text(encoding='utf-8'))
    nodes = [n for n in tree.body if isinstance(n, (ast.FunctionDef, ast.ClassDef))
             and n.name in ('AutoEncoder', 'vector', 'normalise')]
    return hashlib.sha256(ast.dump(ast.Module(body=nodes, type_ignores=[])).encode()).hexdigest()


def arguments():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--run', default='run128', help='Unique experiment name')
    mode = p.add_mutually_exclusive_group()
    mode.add_argument('--resume', action='store_true', help='Continue from the last completed epoch')
    mode.add_argument('--test-only', action='store_true', help='Evaluate the chosen best weights; no training')
    for flag in ('latent', 'seed', 'epochs', 'patience', 'batch-size', 'lr-step', 'threads', 'checkpoint-every'):
        p.add_argument('--' + flag, type=int)
    for flag in ('learning-rate', 'weight-decay', 'lr-gamma', 'min-delta'):
        p.add_argument('--' + flag, type=float)
    p.add_argument('--batch-mode', choices=('mini', 'batch', 'stochastic'))
    p.add_argument('--optimizer', choices=('sgd', 'adam', 'adamw'))
    p.add_argument('--loss', choices=('bce', 'mse'))
    p.add_argument('--scheduler', choices=('none', 'step'))
    p.add_argument('--selection-metric', choices=('loss', 'f1'),
                   help='Validation criterion for best weights and early stopping')
    args = p.parse_args()
    if not re.fullmatch(r'[A-Za-z0-9_-]{1,80}', args.run):
        p.error('Run names must contain 1-80 letters, digits, underscores, or hyphens.')
    return p, args


def settings_for(args, cfg, saved=None):
    result = {**DEFAULTS, **(cfg['training'] if saved is None else saved)}
    for key in DEFAULTS:
        supplied = getattr(args, key, None)
        if supplied is not None:
            if saved is not None and (args.test_only or (key != 'epochs' and supplied != saved.get(key, DEFAULTS[key]))):
                raise ValueError('Resume/test must keep the saved settings. Use a new run for a new experiment.')
            result[key] = supplied
    for key in ('latent', 'epochs', 'batch_size', 'lr_step', 'threads', 'checkpoint_every'):
        if result[key] < 1:
            raise ValueError(f'{key} must be positive.')
    if result['patience'] < 0 or not 0 <= result['seed'] < 2**32:
        raise ValueError('patience must be >= 0; seed must be in [0, 2**32).')
    for key in ('learning_rate', 'weight_decay', 'lr_gamma', 'min_delta'):
        if not math.isfinite(result[key]):
            raise ValueError(f'{key} must be finite.')
    if result['learning_rate'] <= 0 or result['weight_decay'] < 0 or result['min_delta'] < 0:
        raise ValueError('Learning rate must be positive; weight decay/min_delta must be >= 0.')
    if not 0 < result['lr_gamma'] < 1:
        raise ValueError('lr_gamma must be between 0 and 1.')
    for key, choices in [('optimizer', ('sgd', 'adam', 'adamw')), ('loss', ('bce', 'mse')),
                         ('scheduler', ('none', 'step')), ('batch_mode', ('mini', 'batch', 'stochastic')),
                         ('selection_metric', ('loss', 'f1'))]:
        if result[key] not in choices:
            raise ValueError(f'Unsupported {key}: {result[key]}')
    return result


def prepare_data(raw, tag_rules, seed):
    rows = [json.loads(line) for line in raw.decode('utf-8-sig').splitlines() if line.strip()]
    rows.sort(key=lambda row: normalise(row['artist']))
    names = [normalise(row['artist']) for row in rows]
    mbids = [row.get('mbid') for row in rows if row.get('mbid')]
    if len(rows) < 100 or any(not name for name in names):
        raise ValueError('At least 100 valid artists are required.')
    if len(set(names)) != len(names) or len(set(mbids)) != len(mbids):
        raise ValueError('Duplicate artist names or MBIDs were found.')
    for row in rows:
        if any(not isinstance(w, (int, float)) or not math.isfinite(w) or not 0 <= w <= 1
               for w in row['tags'].values()):
            raise ValueError(f'Invalid tag weights: {row["artist"]}')
    ids = list(range(len(rows)))
    random.Random(seed).shuffle(ids)
    a, b = int(len(ids) * .7), int(len(ids) * .85)
    original = dict(train=ids[:a], validation=ids[a:b], test=ids[b:])
    # Vocabulary is fitted ONLY on the training partition.
    frequency = Counter(tag for i in original['train'] for tag, w in rows[i]['tags'].items() if w > 0)
    eligible = {t for t, n in frequency.items() if n >= tag_rules['minimum_frequency']}
    priority = list(dict.fromkeys(t for t in tag_rules['priority_tags'] if t in eligible))
    vocabulary = (priority + [t for t in sorted(eligible, key=lambda t: (-frequency[t], t))
                              if t not in priority])[:tag_rules['maximum_vocabulary']]
    if len(vocabulary) < TOP_K:
        raise ValueError('Fewer than five usable training tags.')
    all_values = np.stack([vector(row['tags'], vocabulary) for row in rows])
    splits = {name: [i for i in part if all_values[i].any()] for name, part in original.items()}
    if any(not part for part in splits.values()):
        raise ValueError('A partition has no nonzero vectors.')
    split_names = {name: [rows[i]['artist'] for i in part] for name, part in splits.items()}
    fingerprint = digest({'source': hashlib.sha256(raw).hexdigest(), 'tags': vocabulary, 'splits': split_names})
    return dict(rows=rows, vocabulary=vocabulary, all_values=all_values, splits=splits,
                values={name: all_values[part] for name, part in splits.items()},
                split_names=split_names, fingerprint=fingerprint,
                discarded={name: len(original[name]) - len(part) for name, part in splits.items()})


def loss_value(logits, target, kind, reduction='mean'):
    if kind == 'bce':
        return nn.functional.binary_cross_entropy_with_logits(logits, target, reduction=reduction)
    # Use the same [0, 1] reconstruction scores for MSE and ranking evaluation.
    return nn.functional.mse_loss(torch.sigmoid(logits), target, reduction=reduction)


def ranking(scores, target, k=TOP_K):
    k = min(k, scores.shape[1])
    top = np.argsort(-scores, axis=1, kind='stable')[:, :k]
    truth = target > 0
    hits = np.take_along_axis(truth, top, axis=1).sum(axis=1)
    positives = truth.sum(axis=1)
    return dict(precision_at_5=float(np.mean(hits / k)),
                recall_at_5=float(np.mean(hits / np.maximum(1, positives))),
                f1_at_5=float(np.mean(2 * hits / np.maximum(1, k + positives))))


def predict(model, values, kind, batch=1024):
    model.eval()
    scores, total = [], 0.
    with torch.inference_mode():
        for start in range(0, len(values), batch):
            x = torch.from_numpy(values[start:start + batch])
            logits = model(x)
            if not torch.isfinite(logits).all():
                raise ValueError('Non-finite model output. Lower the learning rate and use a new run.')
            total += float(loss_value(logits, x, kind, 'sum'))
            scores.append(torch.sigmoid(logits).numpy())
    if not math.isfinite(total):
        raise ValueError('Non-finite evaluation loss. The last completed checkpoint is retained.')
    return total / values.size, np.concatenate(scores)


def atomic_torch_save(path, value):
    temporary = path.with_suffix(path.suffix + '.tmp')
    torch.save(value, temporary)
    # Windows can temporarily deny replacement while another process holds a file.
    # Retry the replacement, preserving the previous checkpoint on failure.
    for attempt in range(8):
        try:
            temporary.replace(path)
            return
        except PermissionError:
            if attempt == 7:
                raise
            if attempt == 0:
                print(f'Permission denied replacing {path.name}; retrying briefly.', flush=True)
            time.sleep(0.1 * (attempt + 1))


def effective_batch_size(settings, count):
    if settings['batch_mode'] == 'batch':
        return count
    if settings['batch_mode'] == 'stochastic':
        return 1
    return min(count, settings['batch_size'])


def validate_resume(settings, checkpoint):
    if checkpoint['epoch'] >= settings['epochs']:
        raise ValueError('No remaining epochs. Extend --epochs, or use --test-only after selection.')
    if settings['patience'] and checkpoint['stale'] >= settings['patience']:
        raise ValueError('This run already early-stopped. Use a new run for different conditions.')


def selection_score(validation_loss, validation_f1, metric):
    # One convention: a higher score is better, including negative loss.
    return validation_f1 if metric == 'f1' else -validation_loss


def better_selection(score, loss, best_score, best_loss):
    return score > best_score + 1e-12 or (abs(score - best_score) <= 1e-12 and loss < best_loss)


def checkpoint_selection(checkpoint):
    # Original checkpoints selected on loss; keep their continuation compatible.
    best_score = checkpoint['best_score'] if 'best_score' in checkpoint else -checkpoint['best_loss']
    anchor_score = checkpoint['anchor_score'] if 'anchor_score' in checkpoint else -checkpoint['anchor_loss']
    return best_score, anchor_score


def checkpoint_due(epoch, settings, stale):
    return (epoch % settings['checkpoint_every'] == 0 or epoch >= settings['epochs']
            or (settings['patience'] > 0 and stale >= settings['patience']))




def example_cases(name, scores, x, ids, data):
    """Show one correct and one wrong per-tag Top-5 retrieval decision if available."""
    top = np.argsort(-scores, axis=1, kind='stable')[:, :TOP_K]
    truth = x > 0
    predicted = np.zeros_like(truth)
    np.put_along_axis(predicted, top, True, axis=1)
    cases, used = [], set()
    for label, mask in [('correct', predicted & truth), ('wrong', predicted ^ truth)]:
        positions = np.argwhere(mask)
        choices = [(int(i), int(j)) for i, j in positions if int(i) not in used]
        if not choices:
            cases.append(dict(split=name, case=label, available=False,
                              reason='No distinct example under the stated per-tag Top-5 criterion.'))
            continue
        # For an error, prefer a wrongly included tag; otherwise show an omitted observed tag.
        i, j = next(((i, j) for i, j in choices if predicted[i, j]), choices[0])
        used.add(i)
        observed = {data['vocabulary'][t]: float(x[i, t]) for t in np.flatnonzero(truth[i])}
        cases.append(dict(split=name, case=label, available=True, artist=data['rows'][ids[i]]['artist'],
            criterion='A tag is predicted present iff it is in Top-5; label present iff observed weight > 0.',
            input_tags=observed, target_tags=observed,
            highlighted_tag=data['vocabulary'][j], label_present=bool(truth[i, j]),
            predicted_present=bool(predicted[i, j]), highlighted_score=float(scores[i, j]),
            reconstructed_scores={data['vocabulary'][t]: float(scores[i, t])
                                  for t in sorted(set(top[i]) | set(np.flatnonzero(truth[i])) | {j})},
            predicted_top5=[dict(tag=data['vocabulary'][t], score=float(scores[i, t]),
                                 correct=bool(truth[i, t])) for t in top[i]]))
    return cases


def configure_plot_font():
    for filename in ('meiryo.ttc', 'msgothic.ttc', 'yugothm.ttc'):
        path = Path('C:/Windows/Fonts') / filename
        if path.exists():
            font_manager.fontManager.addfont(str(path))
            plt.rcParams['font.family'] = font_manager.FontProperties(fname=str(path)).get_name()
            break
    plt.rcParams['axes.unicode_minus'] = False


def write_plots(report, history, best_epoch, results, examples, loss_name, selection_metric='loss'):
    configure_plot_font()
    f1_records = [r for r in history if 'validation_f1_at_5' in r]
    count = 3 if f1_records else 2
    fig, axes = plt.subplots(1, count, figsize=(5 * count, 4), layout='constrained')
    for key, label in [('train_loss', 'Train'), ('validation_loss', 'Validation')]:
        axes[0].plot([r['epoch'] for r in history], [r[key] for r in history], label=label)
    axes[0].axvline(best_epoch, color='gray', linestyle='--', label=f'Selected by {selection_metric}: epoch {best_epoch}')
    axes[0].set(xlabel='Epoch', ylabel=f'{loss_name.upper()} loss', title='Tag reconstruction')
    axes[0].legend()
    axes[1].step([r['epoch'] for r in history], [r['learning_rate'] for r in history], where='post')
    axes[1].set(xlabel='Epoch', ylabel='Learning rate', title='Learning-rate schedule')
    axes[1].set_yscale('log')
    if f1_records:
        axes[2].plot([r['epoch'] for r in f1_records], [r['validation_f1_at_5'] for r in f1_records])
        axes[2].axvline(best_epoch, color='gray', linestyle='--')
        axes[2].set(xlabel='Epoch', ylabel='Validation F1@5', ylim=(0, 1), title='Tag retrieval during training')
    fig.savefig(report / 'loss.png', dpi=160); plt.close(fig)
    partition = 'test' if 'test' in results else 'validation'
    fig, ax = plt.subplots(figsize=(7, 4), layout='constrained')
    locations = np.arange(3)
    for offset, method, label in [(-.2, 'frequent_tags', 'Frequent-tag baseline'), (.2, 'autoencoder', 'Autoencoder')]:
        values = [results[partition][method][key] for key in ('precision_at_5', 'recall_at_5', 'f1_at_5')]
        bars = ax.bar(locations + offset, values, .4, label=label)
        ax.bar_label(bars, fmt='%.3f', fontsize=8)
    ax.set(xticks=locations, xticklabels=['Precision@5', 'Recall@5', 'F1@5'], ylim=(0, 1.12),
           title=f'{partition.title()} tag retrieval', ylabel='Macro average over artists')
    ax.legend(loc='upper center', fontsize=8)
    fig.savefig(report / 'comparison.png', dpi=160); plt.close(fig)
    if not examples:
        return
    fig, axes = plt.subplots(2, 2, figsize=(13, 9), layout='constrained')
    for ax, case in zip(axes.flat, examples):
        ax.set_title(f'{case["split"]}: {case["case"]}', fontsize=11)
        if not case['available']:
            ax.text(.5, .5, 'No example under this criterion', ha='center', va='center')
            ax.set_axis_off()
            continue
        tags = [p['tag'] for p in case['predicted_top5']]
        scores = case['reconstructed_scores']
        for tag, _ in sorted(case['target_tags'].items(), key=lambda item: -item[1])[:3]:
            if tag not in tags:
                tags.append(tag)
        if case['highlighted_tag'] not in tags:
            tags.append(case['highlighted_tag'])
        y = np.arange(len(tags))
        ax.barh(y - .18, [case['target_tags'].get(t, 0.) for t in tags], .36, label='Observed weight: input / target')
        ax.barh(y + .18, [scores[t] for t in tags], .36, label='Reconstructed score')
        ax.set(yticks=y, yticklabels=[('* ' if t == case['highlighted_tag'] else '') + t for t in tags],
               xlim=(0, 1.05), title=f'{case["split"]}: {case["case"]}\n{case["artist"]}')
        ax.tick_params(labelsize=8)
    for ax in axes.flat:
        handles, labels = ax.get_legend_handles_labels()
        if handles:
            fig.legend(handles, labels, loc='outside lower center', ncols=2, fontsize=9)
            break
    fig.suptitle('Top-5 predictions + strongest observed tags; * marks the checked tag', fontsize=12)
    fig.savefig(report / 'examples.png', dpi=160); plt.close(fig)


def report_results(model, data, s, report, history, best_epoch, elapsed, include_test):
    baseline = (data['values']['train'] > 0).mean(axis=0)
    results, examples = {}, []
    for name in (('train', 'validation', 'test') if include_test else ('train', 'validation')):
        x = data['values'][name]
        loss, scores = predict(model, x, s['loss'])
        results[name] = dict(artists=len(x), autoencoder={**ranking(scores, x), 'loss': loss},
                             frequent_tags=ranking(np.broadcast_to(baseline, x.shape), x))
        if include_test and name in ('train', 'test'):
            examples += example_cases(name, scores, x, data['splits'][name], data)
    metrics = dict(best_epoch=best_epoch, epochs_completed=history[-1]['epoch'],
        selection_metric=s['selection_metric'],
        selection_score=selection_score(results['validation']['autoencoder']['loss'],
                                        results['validation']['autoencoder']['f1_at_5'], s['selection_metric']),
        initial_validation_loss=history[0]['validation_loss'], training_seconds=elapsed,
        results=results, scope='Observed-tag reconstruction/retrieval; not recommendation satisfaction.',
        f1_definition='Mean of per-artist 2*TP/(5 + number_of_observed_positive_tags).',
        test_evaluated=include_test)
    save_json(report / 'history.json', history)
    if include_test:
        save_json(report / 'examples.json', examples)
    write_plots(report, history, best_epoch, results, examples, s['loss'], s['selection_metric'])
    text = ['# Training report', '', 'Task: reconstruct the observed music-tag vector through an autoencoder.',
            '', f'Training time: {elapsed:.2f} seconds (completed epochs, including loss evaluation).',
            f'Selected by validation {s["selection_metric"]}: epoch {best_epoch}; completed epochs: {history[-1]["epoch"]}.',
            'Test: evaluated after selection.' if include_test else 'Test: held out; not evaluated in this run stage.',
            '', 'Settings:', '```json', json.dumps(s, indent=2), '```', '',
            '| Split | Method | Precision@5 | Recall@5 | F1@5 |', '|---|---|---:|---:|---:|']
    for name, part in results.items():
        for method in ('frequent_tags', 'autoencoder'):
            m = part[method]
            text.append(f'| {name} | {method} | {m["precision_at_5"]:.4f} | {m["recall_at_5"]:.4f} | {m["f1_at_5"]:.4f} |')
    text += ['', 'Positive labels mean observed tag weights > 0; unobserved does not prove a tag is false.',
             'Examples check one highlighted tag, not whether the entire artist vector was reconstructed perfectly.',
             'Input and target are the same observed weighted vector. Sigmoid scores are not user-like probabilities.',
             'Different loss functions have different scales: compare common retrieval metrics, not raw BCE vs MSE.',
             'No claim about personality accuracy or user satisfaction is measured by these metrics.']
    (report / 'report.md').write_text('\n'.join(text) + '\n', encoding='utf-8')
    save_json(report / 'metrics.json', metrics)

    extra_graphs(model, data, s, report, history, best_epoch)


def export_for_app(model, data, s, folder, tag_rules, run):
    keep = np.flatnonzero(data['all_values'].any(axis=1))
    model.eval()
    with torch.inference_mode():
        embeddings = np.concatenate([model.encoder(torch.from_numpy(data['all_values'][keep[start:start + 1024]])).numpy()
                                     for start in range(0, len(keep), 1024)])
    np.save(folder / 'embeddings.npy', embeddings)
    save_json(folder / 'catalogue.json', [data['rows'][i] for i in keep])
    save_json(folder / 'settings.json', dict(tag_count=len(data['vocabulary']), latent=s['latent'], tag_rules=tag_rules))
    save_json(ROOT / 'models/latest.json', {'run': run})




class TrainingSession:
    """Experiment bookkeeping. Gradient computation remains visible in train.py."""
    def __init__(self, model, optimizer, scheduler, data, settings, folder,
                 fingerprint, signature, checkpoint=None):
        self.model, self.optimizer, self.scheduler = model, optimizer, scheduler
        self.data, self.s, self.folder = data, settings, folder
        self.fingerprint, self.signature = fingerprint, signature
        self.batch_size = effective_batch_size(settings, len(data['values']['train']))
        if checkpoint is None:
            train_loss, train_scores = predict(model, data['values']['train'], settings['loss'])
            val_loss, val_scores = predict(model, data['values']['validation'], settings['loss'])
            self.history = [self.record(0, train_loss, train_scores, val_loss, val_scores, 0., settings['learning_rate'])]
            self.best, self.best_epoch, self.stale, self.elapsed = val_loss, 0, 0, 0.
            f1 = self.history[0]['validation_f1_at_5']
            self.best_score = self.anchor_score = selection_score(val_loss, f1, settings['selection_metric'])
            self.best_weights = copy.deepcopy(model.state_dict())
            self.start_epoch = 1
            self.save_checkpoint(0)
        else:
            model.load_state_dict(checkpoint['model'])
            optimizer.load_state_dict(checkpoint['optimizer'])
            if scheduler is not None:
                scheduler.load_state_dict(checkpoint['scheduler'])
            torch.set_rng_state(checkpoint['torch_rng'])
            self.history, self.best = checkpoint['history'], checkpoint['best_loss']
            self.best_score, self.anchor_score = checkpoint_selection(checkpoint)
            self.best_epoch = checkpoint['best_epoch']
            self.stale, self.elapsed = checkpoint['stale'], checkpoint['training_seconds']
            self.best_weights, self.start_epoch = checkpoint['best_model'], checkpoint['epoch'] + 1

    def record(self, epoch, train_loss, train_scores, val_loss, val_scores, duration, lr):
        train = ranking(train_scores, self.data['values']['train'])
        validation = ranking(val_scores, self.data['values']['validation'])
        return dict(epoch=epoch, train_loss=train_loss, validation_loss=val_loss,
                    **{'train_' + key: value for key, value in train.items()},
                    **{'validation_' + key: value for key, value in validation.items()},
                    learning_rate=lr, epoch_seconds=duration)

    def begin_epoch(self):
        self.started = time.perf_counter()
        self.lr_used = self.optimizer.param_groups[0]['lr']

    def finish_epoch(self, epoch):
        # Evaluate both partitions with the same end-of-epoch weights, no updates.
        train_loss, train_scores = predict(self.model, self.data['values']['train'], self.s['loss'])
        val_loss, val_scores = predict(self.model, self.data['values']['validation'], self.s['loss'])
        val_f1 = ranking(val_scores, self.data['values']['validation'])['f1_at_5']
        score = selection_score(val_loss, val_f1, self.s['selection_metric'])
        duration = time.perf_counter() - self.started
        self.elapsed += duration
        self.history.append(self.record(epoch, train_loss, train_scores, val_loss, val_scores, duration, self.lr_used))
        if better_selection(score, val_loss, self.best_score, self.best):
            self.best_score = score
            self.best, self.best_epoch = val_loss, epoch
            self.best_weights = copy.deepcopy(self.model.state_dict())
        if score > self.anchor_score + self.s['min_delta']:
            self.anchor_score, self.stale = score, 0
        else:
            self.stale += 1
        if self.scheduler is not None:
            self.scheduler.step()
        if checkpoint_due(epoch, self.s, self.stale):
            self.save_checkpoint(epoch)
        if epoch == 1 or epoch % 100 == 0 or epoch >= self.s['epochs']:
            print(f'Epoch {epoch}: train={train_loss:.6f} val={val_loss:.6f} f1={val_f1:.4f} lr={self.lr_used:.3g}', flush=True)
        stop = self.s['patience'] > 0 and self.stale >= self.s['patience']
        if stop:
            print(f'Early stopping: validation {self.s["selection_metric"]} stopped improving.', flush=True)
        return stop

    def save_checkpoint(self, epoch):
        atomic_torch_save(self.folder / 'checkpoint.pt', dict(
            epoch=epoch, model=self.model.state_dict(), optimizer=self.optimizer.state_dict(),
            scheduler=self.scheduler.state_dict() if self.scheduler else None, torch_rng=torch.get_rng_state(),
            best_model=self.best_weights, best_loss=self.best, best_score=self.best_score,
            anchor_score=self.anchor_score, best_epoch=self.best_epoch, stale=self.stale,
            history=self.history, training_seconds=self.elapsed, fingerprint=self.fingerprint,
            model_signature=self.signature, settings=self.s))

    def interrupted(self):
        print('Stopped. Resume from the last SAVED checkpoint with --resume; unsaved epochs repeat.', flush=True)
        raise SystemExit(130)


def trainer_signature():
    sources = [Path(__file__), ROOT / 'train.py', Path(__file__).with_name('training_plots.py')]
    return digest({path.name: ast.dump(ast.parse(path.read_text(encoding='utf-8'))) for path in sources})


def extra_graphs(model, data, s, report, history, best_epoch):
    from training_plots import save_graphs
    converted = []
    for row in history:
        entry = dict(epoch=row['epoch'], train_loss=row['train_loss'], val_loss=row['validation_loss'])
        for old, new in [('precision_at_5', 'precision'), ('recall_at_5', 'recall'), ('f1_at_5', 'f1')]:
            entry['train_' + new] = row.get('train_' + old, float('nan'))
            entry['val_' + new] = row.get('validation_' + old, float('nan'))
        converted.append(entry)
    train_scores = predict(model, data['values']['train'], s['loss'])[1]
    val_scores = predict(model, data['values']['validation'], s['loss'])[1]
    reference = None
    path = ROOT / 'reports/d32_3000/history.json'
    old_settings = path.with_name('settings.json')
    comparable = old_settings.exists() and json.loads(old_settings.read_text(encoding='utf-8'))['fingerprint'] == data['fingerprint']
    if path.exists() and comparable and report.name != 'd32_3000':
        old_history = json.loads(path.read_text(encoding='utf-8'))
        if all('validation_f1_at_5' in row for row in old_history):
            reference = dict(history=old_history, f1=max(row['validation_f1_at_5'] for row in old_history))
    save_graphs(converted, best_epoch,
                (data['values']['train'], train_scores, data['split_names']['train']),
                (data['values']['validation'], val_scores, data['split_names']['validation']),
                data['vocabulary'], report / 'graphs', reference, model.encoder[-1].out_features, s['loss'])

def main(fit):
    parser, args = arguments()
    report, folder = ROOT / 'reports' / args.run, ROOT / 'models' / args.run
    cfg = config()
    try:
        previous = None
        if args.resume or args.test_only:
            previous = json.loads((report / 'settings.json').read_text(encoding='utf-8'))
        elif report.exists() or folder.exists():
            raise ValueError('Run already exists. Choose a new --run name, or use --resume.')
        already_tested = False
        if (report / 'metrics.json').exists():
            already_tested = json.loads((report / 'metrics.json').read_text(encoding='utf-8')).get('test_evaluated', False)
            if already_tested and not args.test_only:
                raise ValueError('This run has already been finalized. Read its saved results; use a new run to train.')
        s = settings_for(args, cfg, previous['training'] if previous else None)
        tag_rules = previous['tag_rules'] if previous else cfg['tags']
        raw = (ROOT / 'data/artists.jsonl').read_bytes()
        data = prepare_data(raw, tag_rules, s['seed'])
        signature = model_signature()
        if previous and (previous['fingerprint'] != data['fingerprint'] or previous['model_signature'] != signature):
            raise ValueError('Dataset/model definition changed. Restore them, or start a new run.')
        checkpoint = torch.load(folder / 'checkpoint.pt', map_location='cpu', weights_only=True) if previous else None
        if checkpoint and (checkpoint['fingerprint'] != data['fingerprint'] or checkpoint['model_signature'] != signature):
            raise ValueError('Checkpoint does not match this dataset/model.')
        if checkpoint and any(s[key] != checkpoint['settings'].get(key, DEFAULTS[key]) for key in DEFAULTS if key != 'epochs'):
            raise ValueError('Saved settings do not match the checkpoint.')
        # If interrupted after the final checkpoint but before metrics.json, rebuild
        # reports from the selected weights instead of attempting another epoch.
        recover_report = (args.resume and not (report / 'metrics.json').exists()
                          and s['epochs'] == checkpoint['settings']['epochs']
                          and (checkpoint['epoch'] >= s['epochs']
                               or (s['patience'] and checkpoint['stale'] >= s['patience'])))
        if args.resume and not recover_report:
            validate_resume(s, checkpoint)
        torch.set_num_threads(s['threads'])
        torch.manual_seed(s['seed'])
        np.random.seed(s['seed'])
        random.seed(s['seed'])
        torch.use_deterministic_algorithms(True)
        model = AutoEncoder(len(data['vocabulary']), s['latent'])
        report.mkdir(parents=True, exist_ok=True)
        folder.mkdir(parents=True, exist_ok=True)
        metadata = dict(training=s, tag_rules=tag_rules, fingerprint=data['fingerprint'], model_signature=signature,
                        source_sha256=hashlib.sha256(raw).hexdigest(), input_tags=len(data['vocabulary']),
                        split_counts={n: len(v) for n, v in data['values'].items()},
                        discarded_zero_vectors=data['discarded'], vocabulary_fit='train only',
                        effective_batch_size=effective_batch_size(s, len(data['values']['train'])),
                        optimizer_steps_per_epoch=math.ceil(len(data['values']['train']) /
                                                           effective_batch_size(s, len(data['values']['train']))),
                        parameters=sum(p.numel() for p in model.parameters()))
        if previous:
            metadata['resume_history'] = previous.get('resume_history', [])
        if args.resume:
            metadata['resume_history'].append(dict(epoch=checkpoint['epoch'], utc=datetime.now(timezone.utc).isoformat()))
        save_json(report / 'settings.json', metadata)
        save_json(report / 'splits.json', data['split_names'])
        save_json(folder / 'vocabulary.json', data['vocabulary'])
        save_json(report / 'packages.json', dict(python=sys.version, platform=platform.platform(),
                  **{name: version(name) for name in ('torch', 'numpy', 'matplotlib')}))
        (report / 'architecture.txt').write_text(str(model) + f'\nParameters: {metadata["parameters"]}\n', encoding='utf-8')
        print(f'Artists: {len(data["rows"])}; tags: {len(data["vocabulary"])}; partitions: {metadata["split_counts"]}', flush=True)
        if args.test_only or recover_report:
            model.load_state_dict(checkpoint['best_model'])
            history, best_epoch, elapsed = checkpoint['history'], checkpoint['best_epoch'], checkpoint['training_seconds']
            if recover_report:
                print('Training already finished; recovering reports from the selected weights.', flush=True)
        else:
            optimizer_type = dict(sgd=torch.optim.SGD, adam=torch.optim.Adam, adamw=torch.optim.AdamW)[s['optimizer']]
            optimizer = optimizer_type(model.parameters(), lr=s['learning_rate'], weight_decay=s['weight_decay'])
            scheduler = (torch.optim.lr_scheduler.StepLR(optimizer, step_size=s['lr_step'], gamma=s['lr_gamma'])
                         if s['scheduler'] == 'step' else None)
            history, best_epoch, elapsed = fit(model, optimizer, scheduler, data, s, folder,
                                             data['fingerprint'], signature, checkpoint)
        atomic_torch_save(folder / 'model.pt', model.state_dict())
        if not already_tested:
            report_results(model, data, s, report, history, best_epoch, elapsed, args.test_only)
        else:
            print('Reusing the saved final test results; rebuilding the app export only.', flush=True)
        if args.test_only:
            export_for_app(model, data, s, folder, tag_rules, args.run)
            print('Final test complete. Exported the selected model for app.py.', flush=True)
        else:
            print('Training complete. Compare VALIDATION results before using --test-only.', flush=True)
        print(f'Saved models/{args.run} and reports/{args.run}.', flush=True)
    except (ValueError, FileNotFoundError, json.JSONDecodeError) as error:
        parser.error(str(error))

