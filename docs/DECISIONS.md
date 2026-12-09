# 技术决策记录
| # | 决策 | 理由 / 状态 |
|---|---|---|
| D1 | 桥接用 localhost HTTP(HttpListener),非 Native Messaging | 实现与测试简单;已加回环绑定、随机令牌、Origin 前缀校验、64KB 上限、30 次/分钟限流。**未对比 Native Messaging 的最终优劣,待评估**(Native Messaging 无需开端口,安全面更小,但需注册表项,与便携目标冲突) |
| D2 | 密钥库:PBKDF2-HMAC-SHA256(600k)+AES-256-GCM | BCL 无 Argon2id。**需安全审查**确认迭代数、升级到 Argon2id 的路径 |
| D3 | 指纹:规范化题干+排序选项文本 → SHA-256 | 选项顺序/题号/标点变化不影响指纹;已修复"首位数字被当题号"的缺陷(见测试) |
| D4 | 失败不入去重集合 | 允许重试 |
| D5 | 扩展用 activeTab + 手动注入,不声明全站 content_scripts | 仅在用户点击启用的标签页读取,权限最小 |
| D6 | 屏幕捕获与 OCR（单显示器） | 桌面端默认采用 Windows 10/11 内置 WinRT `Windows.Media.Ocr.OcrEngine`（0 MB 额外体积、离线、无第三方许可证风险、CPU 快，依赖系统语言包），并通过 `IOcrProvider` + `ExternalCommandOcrProvider` 支持在 `models/` 接入 PaddleOCR(ONNX, Apache-2.0, ~40–80MB) 或 Tesseract(Apache-2.0, 中文弱于前两者)。捕获仅限单屏主显示器、用户手动框选触发（标准 GDI `BitBlt`），检测到受保护黑屏直接抛 `CaptureDeniedException` 停止，不绕过。 |
| D7 | 毛玻璃用半透明画刷实现,未用 Acrylic API | 在 Linux 无法验证 Win32 模糊效果;**待 Windows 实机评估** |
| D8 | 目标框架 net10.0;WPF 在 Linux 以 EnableWindowsTargeting 仅做编译检查 | 无法在 Linux 运行 |
