# 오픈소스 고지

LunaCapture 코드는 [MIT 라이선스](https://github.com/Yeohyundong/LunaCapture/blob/main/LICENSE)로 배포합니다. 아래 구성 요소에는 각각의 라이선스가 적용됩니다.

| 구성 요소 | 쓰는 곳 | 라이선스 | 전문 |
| --- | --- | --- | --- |
| [Pretendard](https://github.com/orioncactus/pretendard)를 수정한 Luna Sans | 앱 글꼴 | SIL OFL 1.1 | `Pretendard-LICENSE.txt`, `LunaSans-NOTICE.txt` |
| [Google Noto Emoji](https://github.com/googlefonts/noto-emoji) | 이모지 그림 | Apache 2.0 | `NotoEmoji-LICENSE.txt` |
| [.NET](https://github.com/dotnet/runtime) | 앱 실행 기반 | MIT | 이 문서 아래 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | 사진 도구 실행 엔진 | MIT | `ONNXRuntime-LICENSE.txt`, `ONNXRuntime-Notices.txt` |
| [BiRefNet Lite](https://huggingface.co/AssetFurnace/birefnet-lite-onnx) | 배경 제거 모델 | MIT | `BiRefNet-LICENSE.txt` |
| [Real-ESRGAN General](https://huggingface.co/Heliosoph/realesrgan-onnx) | 화질 개선 모델 | BSD 3-Clause | `Real-ESRGAN-LICENSE.txt` |
| Philip Hofmann의 [4xNomosWebPhoto_RealPLKSR](https://github.com/Phhofm/models/releases/tag/4xNomosWebPhoto_RealPLKSR) | 화질 개선의 정밀 모델 | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | `RealPLKSR-NOTICE.txt` |

전문 파일은 배포 ZIP에 들어 있습니다. 저장소에서는 [licenses](https://github.com/Yeohyundong/LunaCapture/tree/main/licenses), [Emoji](https://github.com/Yeohyundong/LunaCapture/tree/main/src/LunaCapture/Emoji), [Notices](https://github.com/Yeohyundong/LunaCapture/tree/main/src/LunaCapture/Imaging/Notices) 폴더에 있습니다. AI 모델은 앱에 포함되지 않으며 사진 도구를 처음 쓸 때 내려받습니다. ONNX Runtime 실행 파일은 Microsoft Store판에는 포함되고 GitHub판에서는 모델과 함께 내려받습니다.

피드백 서버에 사용한 라이브러리의 라이선스는 각 패키지와 `serverless/feedback-api`의 라이선스 파일을 따릅니다.

## .NET

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
