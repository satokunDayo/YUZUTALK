"""Readable PyTorch training; data/evaluation/checkpoints live in training_support.py.
Use the same --run, --epochs, --resume, --test-only options as before.
"""
import torch
from training_support import (DEFAULTS, TrainingSession, loss_value, main,
                              model_signature, prepare_data, selection_score, trainer_signature)


def fit(model, optimizer, scheduler, data, s, folder, fingerprint, signature, checkpoint=None):
    state = TrainingSession(model, optimizer, scheduler, data, s, folder, fingerprint, signature, checkpoint)
    x_train = torch.from_numpy(data['values']['train'])
    try:
        for epoch in range(state.start_epoch, s['epochs'] + 1):
            state.begin_epoch()
            model.train()
            for indices in torch.randperm(len(x_train)).split(state.batch_size):
                x = x_train[indices]
                optimizer.zero_grad(set_to_none=True)
                loss = loss_value(model(x), x, s['loss'])
                if not torch.isfinite(loss):
                    raise ValueError('Non-finite loss. Lower the learning rate and use a new run.')
                loss.backward()
                optimizer.step()
            if state.finish_epoch(epoch):
                break
    except KeyboardInterrupt:
        state.interrupted()
    model.load_state_dict(state.best_weights)
    return state.history, state.best_epoch, state.elapsed


if __name__ == '__main__':
    main(fit)
