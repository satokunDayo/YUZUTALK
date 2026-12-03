# Training report

Task: reconstruct the observed music-tag vector through an autoencoder.

Training time: 390.11 seconds (completed epochs, including loss evaluation).
Selected by validation f1: epoch 4221; completed epochs: 6000.
Test: evaluated after selection.

Settings:
```json
{
  "latent": 32,
  "seed": 42,
  "epochs": 6000,
  "patience": 0,
  "batch_size": 64,
  "learning_rate": 0.0006,
  "batch_mode": "mini",
  "optimizer": "adam",
  "loss": "bce",
  "weight_decay": 3e-07,
  "scheduler": "none",
  "lr_step": 10,
  "lr_gamma": 0.5,
  "min_delta": 1e-06,
  "threads": 4,
  "selection_metric": "f1",
  "checkpoint_every": 10
}
```

| Split | Method | Precision@5 | Recall@5 | F1@5 |
|---|---|---:|---:|---:|
| train | frequent_tags | 0.2617 | 0.3610 | 0.2601 |
| train | autoencoder | 0.6846 | 0.8626 | 0.6762 |
| validation | frequent_tags | 0.2393 | 0.3475 | 0.2482 |
| validation | autoencoder | 0.4946 | 0.7276 | 0.5180 |
| test | frequent_tags | 0.2212 | 0.3820 | 0.2466 |
| test | autoencoder | 0.4867 | 0.7566 | 0.5244 |

Positive labels mean observed tag weights > 0; unobserved does not prove a tag is false.
Examples check one highlighted tag, not whether the entire artist vector was reconstructed perfectly.
Input and target are the same observed weighted vector. Sigmoid scores are not user-like probabilities.
Different loss functions have different scales: compare common retrieval metrics, not raw BCE vs MSE.
No claim about personality accuracy or user satisfaction is measured by these metrics.
