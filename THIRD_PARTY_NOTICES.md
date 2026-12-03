# Third-party notices

The MIT licence in LICENSE applies to this project's own source code, as scoped in
README.md. It does not replace the following licences or grant rights to third-party
software, model weights or artwork.

## MusicBrainz

Artist metadata and genre-derived artifacts: see DATA_LICENSE.md. Preserve that
notice in the application ZIP as well as in the source repository.

## Qwen3-4B-Instruct-2507

Copyright 2024 Alibaba Cloud. Licensed under Apache License 2.0.

- Original model: https://huggingface.co/Qwen/Qwen3-4B-Instruct-2507
- Original licence: https://huggingface.co/Qwen/Qwen3-4B-Instruct-2507/raw/main/LICENSE
- Included licence: licenses/Qwen-APACHE-2.0.txt
- Q4_K_M conversion distribution: https://huggingface.co/bartowski/Qwen3-4B-Instruct-2507-GGUF

The model is used locally without additional fine-tuning. GGUF weights are not part
of the source repository. If distributing weights, retain this licence and any
applicable notices supplied with the actual weight distribution. A conversion is
not an endorsement by the original model authors.

## llama.cpp

Copyright (c) 2023-2026 The ggml authors. MIT License.

- Project: https://github.com/ggml-org/llama.cpp
- Included licence: licenses/llama.cpp-LICENSE.txt

When distributing the Vulkan runtime, also retain all notices shipped with that
runtime, including LICENSE-LLVM-OpenMP. The two licence files supplied here do not
replace notices for other bundled runtime dependencies.

## Unity and packages

Unity, Unity Inference Engine and other packages remain subject to their respective
licences and distribution terms. Preserve applicable notices from the actual Unity
build and installed packages. They are not relicensed by the project's MIT licence.

## Character artwork and persona

The Yuzu design was developed using Days AI, then manually pixel-edited and processed
with the author's GB-style conversion tool. Character artwork and persona text are
not included in the source-code MIT grant unless separately stated by their rights
holders. The current prompts are published for implementation review.
