# Third-party notices

The app uses the components below. Voice features (speech from text and voice cloning) and image and video generation
each use the components listed under their headings. Model files are downloaded by the user to the host's model folders;
none is bundled with the app. The helper `portal-voice-server.exe` ships in `engine\voice\`.

## sherpa-onnx

Speech runtime used by the voice helper (org.k2fsa.sherpa.onnx 2.0.4, with ONNX Runtime).
Licence: Apache License 2.0. Copyright the k2-fsa authors. https://github.com/k2-fsa/sherpa-onnx
ONNX Runtime: MIT licence, Copyright Microsoft Corporation.

## ONNX Runtime with DirectML (picture upscaling)

Model runtime used by the upscale helper `portal-upscale.exe`, which ships in `engine\upscale\` (Microsoft.ML.OnnxRuntime.DirectML 1.23.0, with DirectML).
Licence: MIT, Copyright Microsoft Corporation. https://github.com/microsoft/onnxruntime
The upscale models are downloaded by the user to the host's model folders; none is bundled.
The same runtime runs the face models in the vision helper `portal-vision.exe` (`engine\vision\`).

## YuNet face detector (face_detection_yunet_2023mar)

Face detection model from the OpenCV model zoo (https://github.com/opencv/opencv_zoo, models/face_detection_yunet),
by Shiqi Yu and contributors. Licence: MIT. Used unchanged (`engine\vision-models\face_detection_yunet_2023mar.onnx`).

## SFace face recognition (face_recognition_sface_2021dec)

Face recognition model from the OpenCV model zoo (https://github.com/opencv/opencv_zoo, models/face_recognition_sface),
by Yaoyao Zhong and Weihong Deng (paper: "SFace: Sigmoid-Constrained Hypersphere Loss for Robust Face Recognition").
Licence of the weights: Apache License 2.0. Used unchanged (`engine\vision-models\face_recognition_sface_2021dec.onnx`).
The model was trained on MS-Celeb-1M; until the terms of that data set are reviewed it is listed as `non_commercial`
and is left out of Store packages (portable and personal builds only).

## SigLIP 2 base patch16-224 (picture and text embeddings)

Picture and text embedding model by Google (paper: "SigLIP 2: Multilingual Vision-Language Encoders with Improved Semantic
Understanding, Localization, and Dense Features"), model repository https://huggingface.co/google/siglip2-base-patch16-224.
Licence of the weights and code: Apache License 2.0. The ONNX files are exports of the repository
https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX (commit ba1f3b0, picture tower `vision_model.onnx`,
text tower `text_model_int8.onnx`, and its `tokenizer.json`), used unchanged as `engine\vision-models\siglip2-base-p16-224.vision.onnx`,
`siglip2-base-p16-224.text.int8.onnx` and `siglip2-base-p16-224.tokenizer.json`. The tokenizer is the Gemma SentencePiece
vocabulary that the SigLIP 2 repository ships under the same licence. The host tokenises with its own code.

## Kokoro-82M (built-in voices)

Text-to-speech model, multi-language v1.0 export for sherpa-onnx.
Licence: Apache License 2.0. https://huggingface.co/hexgrad/Kokoro-82M

## Whisper base.en (speech to text)

Speech recognition model by OpenAI, ONNX export for sherpa-onnx (sherpa-onnx-whisper-base.en).
Licence: MIT License. Copyright (c) 2022 OpenAI. https://github.com/openai/whisper

## Pocket TTS (voice cloning)

Text-to-speech model by Kyutai. The model weights are licensed under Creative Commons Attribution 4.0 (CC-BY-4.0):
https://creativecommons.org/licenses/by/4.0/ . Credit: "Pocket TTS" by Kyutai, https://huggingface.co/kyutai/pocket-tts .
The ONNX export code is licensed under Apache License 2.0 (https://github.com/KevinAHM/pocket-tts-onnx-export).
The weights are used unchanged apart from the ONNX export. Use voice cloning only with the speaker's consent.

## stable-diffusion.cpp

Image and video generation runtime (sd-cli.exe, Vulkan and CPU builds), built from the leejet/stable-diffusion.cpp project.
Licence: MIT License. Copyright (c) 2023 leejet. https://github.com/leejet/stable-diffusion.cpp

## ggml

Tensor library used by stable-diffusion.cpp and the llama.cpp runtime.
Licence: MIT License. Copyright (c) 2023-2026 The ggml authors. https://github.com/ggml-org/ggml

## Wan 2.1 Text-to-Video 1.3B (video generation)

Text-to-video model by Alibaba Wan-AI. Downloaded by the user, not bundled. Credit: "Wan 2.1" by Alibaba Wan-AI,
https://huggingface.co/Wan-AI/Wan2.1-T2V-1.3B .
Licence: Apache License 2.0 (https://huggingface.co/Wan-AI/Wan2.1-T2V-1.3B/blob/main/LICENSE.txt).

## Stable Diffusion 1.5 (image generation)

Text-to-image model originally by Runway and CompVis. Downloaded by the user, not bundled.
Licence: CreativeML OpenRAIL-M (https://huggingface.co/spaces/CompVis/stable-diffusion-license). The licence's use
restrictions apply to the model and to what it generates, including its list of prohibited uses.

## llama.cpp

Chat and embedding runtime (llama-server.exe) used by the host.
The NVIDIA CUDA 12 builds of llama.cpp and stable-diffusion.cpp are downloaded on demand for NVIDIA cards and
carry the same MIT licences; they use the NVIDIA CUDA runtime below.
Licence: MIT License. Copyright the llama.cpp authors. https://github.com/ggml-org/llama.cpp

## libwebp and libwebm

Image and video file libraries shipped with the stable-diffusion.cpp build (libwebp.dll, webm.dll).
Licence: BSD 3-Clause. Copyright (c) 2010, Google Inc. The full licence texts ship next to the files as libwebp.txt
and libwebm.txt. https://chromium.googlesource.com/webm/libwebp

## BoringSSL

Secure-connection library shipped with the stable-diffusion.cpp builds from master-1206 on (used for model downloads inside the engine).
Licence: a mix of OpenSSL, SSLeay, ISC and MIT-style terms, as set out by Google. The full licence text ships next to the files as boringssl.txt.
https://boringssl.googlesource.com/boringssl/

## UMT5-XXL text encoder (used with Wan 2.1)

Text encoder by Google (umt5-xxl), in the GGUF conversion by city96. Downloaded by the user, not bundled.
Licence: Apache License 2.0. https://huggingface.co/google/umt5-xxl , https://huggingface.co/city96/umt5-xxl-encoder-gguf

## FFmpeg

Video and audio tools (ffmpeg.exe, ffprobe.exe and the FFmpeg shared libraries in engine\ffmpeg) used for MP4 output,
last-frame pictures, joining clips and reading MP3 voice samples. Credit: the FFmpeg developers, https://ffmpeg.org .
Licence: GNU Lesser General Public License version 3 or later (LGPL-3.0-or-later); the build is configured with
--enable-version3 and without GPL-only or non-free components (no libx264). The licence text ships as
engine\ffmpeg\LICENSE.txt. The libraries are shared (DLLs next to the programs), so they can be replaced by a build
of the same FFmpeg version.
Build: BtbN/FFmpeg-Builds, release autobuild-2026-11-27-12-42 (ffmpeg-n8.1.3-41-ga8029b6528-win64-lgpl-shared-8.1.zip),
https://github.com/BtbN/FFmpeg-Builds/releases/tag/autobuild-2026-11-27-12-42 .
Source code of this exact build: FFmpeg release n8.1.3, https://github.com/FFmpeg/FFmpeg/tree/n8.1.3 (the build adds
the commits up to a8029b6528, listed in the FFmpeg repository history), with the build recipe and patches in
https://github.com/BtbN/FFmpeg-Builds . H.264 video is encoded with the Windows Media Foundation encoder that Windows
provides (h264_mf), not with a bundled encoder; AAC audio is encoded with the Windows Media Foundation AAC encoder (aac_mf), also supplied by Windows. The host never calls FFmpeg's own AAC encoder.

## NVIDIA CUDA runtime

Downloaded on demand, only on PCs with an NVIDIA card and only after the user agrees; not part of the app package.
The CUDA 12 builds of llama.cpp and stable-diffusion.cpp share one copy of the NVIDIA CUDA runtime libraries
(cudart, cuBLAS and cuBLASLt, for example cudart64_12.dll, cublas64_12.dll and cublasLt64_12.dll), stored in
engines\cudart12\ in the host's data folder. These files are redistributable under Attachment A of the NVIDIA CUDA
Toolkit End User License Agreement and are distributed unmodified, in binary form only.
Copyright (c) NVIDIA Corporation. All rights reserved. NVIDIA, CUDA and cuBLAS are trademarks of NVIDIA Corporation.
Licence: NVIDIA CUDA Toolkit End User License Agreement, https://docs.nvidia.com/cuda/eula/index.html . By using
these files you agree to the terms of that agreement; the files may not be extracted from the app for any other use,
reverse engineered or modified. NVIDIA provides them "as is", without warranty of any kind.

## flag-icons

Country flags in the language picker (Assets/Flags, 4x3 set) come from flag-icons by Panayiotis Lipiridis, https://github.com/lipis/flag-icons, under the MIT License. Copyright (c) 2013 Panayiotis Lipiridis. Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## SwarmUI

The ComfyUI WebSocket progress message-parsing pattern in `ComfyUiWebSocketProgress.cs` is adapted from SwarmUI (https://github.com/mcmonkeyprojects/SwarmUI) under the MIT License. Copyright (c) mcmonkeyprojects / SwarmUI contributors. Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
