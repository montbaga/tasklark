# Third-party notices, Taski for Ubuntu

## In the package

| Part | License |
| --- | --- |
| [.NET](https://github.com/dotnet/runtime) | MIT |
| [Microsoft.Extensions.AI.Abstractions](https://github.com/dotnet/extensions) 11.1.0 | MIT |
| [NAudio.Core](https://github.com/naudio/NAudio) 2.2.1 | MIT |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) 0.95.2 | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp), with [Skia](https://skia.org) | MIT, and BSD-3-Clause for Skia |
| [Whisper.net](https://github.com/sandrohanea/whisper.net) 1.9.6, with [whisper.cpp](https://github.com/ggml-org/whisper.cpp) | MIT |
| [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 2.0.4, Xiaomi Corporation | Apache-2.0, on Ubuntu in /usr/share/common-licenses/Apache-2.0 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime), in sherpa-onnx | MIT |

Everything else comes from Ubuntu itself, such as GTK, GJS, Tesseract and eSpeak NG. The package only asks for it.

## Downloaded by the app, when you ask for it

Addresses and SHA-256 fingerprints are in [models.json](src/Brain/models.json).

| Part | License |
| --- | --- |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) b13709, © The ggml authors | MIT |
| Gemma 4 E2B, Google; [GGUF by Unsloth](https://huggingface.co/unsloth/gemma-4-E2B-it-qat-GGUF) | Apache-2.0 |
| [Silero VAD](https://github.com/snakers4/silero-vad) v5 | MIT |
| Parakeet TDT 0.6B v3, NVIDIA; [ONNX by the sherpa-onnx project](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8) | CC-BY-4.0 |
| Whisper large-v3-turbo, OpenAI (only when you get it); [GGML by the whisper.cpp project](https://huggingface.co/ggerganov/whisper.cpp) | MIT |
| IndicConformer Hindi, AI4Bharat (only when Hindi is switched on); [int8 ONNX](https://huggingface.co/daxpatel235/sherpa-onnx-indicconformer-hi-ctc-int8) | MIT |

## MIT License

The parts in the package under MIT:

- .NET: Copyright (c) .NET Foundation and Contributors
- Microsoft.Extensions.AI.Abstractions: Copyright (c) .NET Foundation. All rights reserved.
- NAudio: Copyright 2020 Mark Heath
- Tmds.DBus.Protocol: Copyright (c) 2016-2026 Tom Deseyn and contributors
- SkiaSharp: Copyright (c) 2015-2016 Xamarin, Inc. Copyright (c) 2017-2018 Microsoft Corporation.
- ONNX Runtime: Copyright (c) Microsoft Corporation
- Whisper.net: Copyright (c) 2024 sandrohanea
- whisper.cpp: Copyright (c) 2023-2026 The ggml authors

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Skia

Copyright (c) 2011 Google Inc. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

- Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.
- Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.
- Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
