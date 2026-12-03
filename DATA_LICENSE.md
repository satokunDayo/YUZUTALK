# MusicBrainz data and generated artifacts

Source: MusicBrainz, contributed by the MusicBrainz community and provided by the MetaBrainz Foundation.

- Source: https://musicbrainz.org/
- Data licence: https://musicbrainz.org/doc/About/Data_License
- Data categories: https://musicbrainz.org/doc/MusicBrainz_Database
- Genre associations and vote counts: Creative Commons Attribution-NonCommercial-ShareAlike 3.0 Unported.
- Licence: https://creativecommons.org/licenses/by-nc-sa/3.0/
- Core artist names, identifiers, aliases and area information: CC0. This notice does not impose new restrictions on those core facts.

## Processing and scope

The current model uses 750 artists collected from MusicBrainz. Artist identities were
resolved by MBID and deduplicated. Non-positive genre votes were discarded. Positive
votes were divided by each artist's maximum count. The vocabulary was fitted using
the training split only. A fresh 32-dimensional autoencoder was trained from these
vectors, and its encoder was exported to ONNX. Per-artist source URLs and retrieval
dates are retained in the collection records.

Genre-derived data and our contributions to the catalogue, embeddings, trained
weights, ONNX encoder and evaluation figures are provided under CC BY-NC-SA 3.0.
This scope includes docs/model-evaluation/ and these generated artifacts when
distributed in an application ZIP. It does not assert that every trained model is
necessarily a legal adaptation of its training data.

Retain this notice when redistributing these artifacts. Credit MusicBrainz, provide
the licence link, identify the processing above, and comply with NonCommercial and
ShareAlike. MusicBrainz and MetaBrainz do not endorse this application.

The code licence in LICENSE does not relicense these artifacts. Independent source
code, character artwork and third-party software are separate; see README.md and
THIRD_PARTY_NOTICES.md for their scope.
