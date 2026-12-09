# StudiaAI

Windows 便携式 AI 学习辅助:在**你授权**的前提下读取题目文字,调用**你自己配置**的 AI 服务(默认面向 OmniRoute,也支持任意 OpenAI-compatible 接口),在置顶悬浮窗中展示参考答案与解析。

> 不自动填写、不自动提交、不刷课、不绕过监考或受保护环境。仅用于自学与作业辅导,不得用于有监考的考试。

## 当前状态(v0.2.0,Phase 0–6 + Phase 8 脚本)
见 [docs/PROGRESS.md](docs/PROGRESS.md) 与 [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md)。**尚未在真实 Windows 上运行验证 WPF 界面与 Windows OCR。**

## 结构
`src/StudiaAI.Core`(模型/指纹/密钥库)· `.AI`(OpenAI 兼容客户端)· `.Storage`(SQLite + 分析编排)· `.LocalBridge`(扩展本地桥)· `.Ocr`(临时截图清理/受保护检测/OCR 流水线)· `.Desktop`(WPF + 单屏捕获 + Windows OCR)· `browser-extension/`(MV3)· `tests/`

## 构建与测试(Windows x64,.NET 10 SDK,Node 20+)
```powershell
./scripts/test.ps1     # 全部自动化测试
./scripts/build.ps1    # 生成 artifacts/portable/StudiaAI
```
使用方法见 [docs/USER_GUIDE.md](docs/USER_GUIDE.md)。
