// StudiaAI Frida Bypass Script - Anti Control Enhanced
// 目标：学习通 V1.4.6 (cxstudy.exe)
// 功能：绕过代码加密、提取题目、对抗 CxHelperExt.node 窗口控制

const STUDIAI_HWNDS = new Set(); // C# 侧通过 FridaBridge 注册自己的 hwnd

function registerStudiaHwnd(hwnd) {
    STUDIAI_HWNDS.add(hwnd.toString());
    console.log("[AntiControl] Registered StudiaAI hwnd:", hwnd);
}

function unregisterStudiaHwnd(hwnd) {
    STUDIAI_HWNDS.delete(hwnd.toString());
    console.log("[AntiControl] Unregistered StudiaAI hwnd:", hwnd);
}

// ========== 1. 代码保护绕过：CompileExt.node RunFile dump ==========
function hookCompileExt() {
    const mod = Process.findModuleByName("CompileExt.node");
    if (!mod) {
        console.log("[Bypass] CompileExt.node not loaded yet");
        return;
    }

    // RunFile: 解密 .jscx -> V8 字节码 -> 执行
    const runFile = mod.findExportByName("RunFile");
    if (runFile) {
        Interceptor.attach(runFile, {
            onEnter(args) {
                this.filename = args[0].readUtf8String();
                console.log("[Bypass] RunFile called:", this.filename);
            },
            onLeave(retval) {
                // args[2] = exports (解密后的模块导出对象)
                const exportsPtr = this.context.rdx; // 第3个参数
                try {
                    const code = Memory.readByteArray(exportsPtr, 0x10000);
                    if (code && code.length > 0) {
                        const fs = require("fs");
                        const safeName = this.filename.replace(/[\\/:*?"<>|]/g, "_");
                        fs.writeFileSync(`/dump/${safeName}.js`, code);
                        console.log("[Bypass] Dumped decrypted module:", safeName);
                    }
                } catch (e) {
                    console.log("[Bypass] Dump failed:", e);
                }
            }
        });
        console.log("[Bypass] Hooked CompileExt.RunFile");
    }

    // verifyFileData: 完整性校验 -> 永真
    const verifyFileData = mod.findExportByName("verifyFileData");
    if (verifyFileData) {
        Interceptor.attach(verifyFileData, {
            onLeave(retval) {
                retval.replace(1);
            }
        });
        console.log("[Bypass] Hooked verifyFileData -> always true");
    }

    // GetDbKey: 数据库密钥派生 -> 返回固定值或拦截 sqlcipher PRAGMA key
    const getDbKey = mod.findExportByName("GetDbKey");
    if (getDbKey) {
        Interceptor.attach(getDbKey, {
            onLeave(retval) {
                // retval 是 napi_value，这里简单返回 undefined 让上层用默认
                // 更彻底的做法是 hook sqlite3_key_v2
            }
        });
    }
}

// ========== 2. 对抗 CxHelperExt.node 窗口控制 ==========
function hookCxHelperExt() {
    const mod = Process.findModuleByName("CxHelperExt.node");
    if (!mod) {
        console.log("[AntiControl] CxHelperExt.node not loaded yet");
        return;
    }

    // N_ShowWindow: 抢前台、强制置顶
    const showWin = mod.findExportByName("N_ShowWindow");
    if (showWin) {
        Interceptor.attach(showWin, {
            onEnter(args) {
                const hwnd = args[0];
                if (STUDIAI_HWNDS.has(hwnd.toString())) {
                    this.block = true;
                    console.log("[AntiControl] Blocked N_ShowWindow on StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(0); // 返回 FALSE 表示失败
            }
        });
        console.log("[AntiControl] Hooked N_ShowWindow");
    }

    // N_CloseWindow: 发 WM_CLOSE 关闭窗口
    const closeWin = mod.findExportByName("N_CloseWindow");
    if (closeWin) {
        Interceptor.attach(closeWin, {
            onEnter(args) {
                const hwnd = args[0];
                if (STUDIAI_HWNDS.has(hwnd.toString())) {
                    this.block = true;
                    console.log("[AntiControl] Blocked N_CloseWindow on StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(0);
            }
        });
        console.log("[AntiControl] Hooked N_CloseWindow");
    }

    // N_GobackDesktop: Shell 级"回到桌面"，最小化所有非系统窗口
    const goBack = mod.findExportByName("N_GobackDesktop");
    if (goBack) {
        Interceptor.attach(goBack, {
            onEnter(args) {
                console.log("[AntiControl] N_GobackDesktop called, preventing...");
                this.block = true;
            },
            onLeave(retval) {
                if (this.block) retval.replace(0);
            }
        });
        console.log("[AntiControl] Hooked N_GobackDesktop");
    }

    // N_GetWindowThumbnail: 缩略图捕获
    const thumb = mod.findExportByName("N_GetWindowThumbnail");
    if (thumb) {
        Interceptor.attach(thumb, {
            onEnter(args) {
                const hwnd = args[0];
                if (STUDIAI_HWNDS.has(hwnd.toString())) {
                    this.block = true;
                    console.log("[AntiControl] Blocked N_GetWindowThumbnail on StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(0);
            }
        });
        console.log("[AntiControl] Hooked N_GetWindowThumbnail");
    }

    // N_GetDesktopWindowInfo: 枚举桌面窗口信息
    const deskInfo = mod.findExportByName("N_GetDesktopWindowInfo");
    if (deskInfo) {
        Interceptor.attach(deskInfo, {
            onEnter(args) {
                // 这个函数通常返回窗口列表，我们可以在返回时过滤掉 StudiaAI 的 hwnd
                this.filter = true;
            },
            onLeave(retval) {
                if (this.filter) {
                    // retval 是 napi_value (Array)，比较复杂，这里简单标记
                    console.log("[AntiControl] N_GetDesktopWindowInfo called, consider filtering retval");
                }
            }
        });
    }
}

// ========== 3. 拦截 user32 关键消息发送 ==========
function hookUser32Messages() {
    // PostMessageW: 学习通用 PostMessageW(hwnd, WM_CLOSE/WM_SYSCOMMAND) 关闭/最小化
    const postMsg = Module.findExportByName("user32.dll", "PostMessageW");
    if (postMsg) {
        Interceptor.attach(postMsg, {
            onEnter(args) {
                const hwnd = args[0];
                const msg = args[1].toInt32();
                const wParam = args[2].toInt32();
                if (STUDIAI_HWNDS.has(hwnd.toString()) &&
                    (msg === 0x0010 || // WM_CLOSE
                     (msg === 0x0112 && (wParam === 0xF060 || wParam === 0xF020)))) { // WM_SYSCOMMAND SC_CLOSE/SC_MINIMIZE
                    this.block = true;
                    console.log("[AntiControl] Blocked PostMessageW", msg === 0x0010 ? "WM_CLOSE" : "WM_SYSCOMMAND", "to StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(0);
            }
        });
        console.log("[AntiControl] Hooked user32.PostMessageW");
    }

    // SendMessageW: 同步发送消息，也拦截
    const sendMsg = Module.findExportByName("user32.dll", "SendMessageW");
    if (sendMsg) {
        Interceptor.attach(sendMsg, {
            onEnter(args) {
                const hwnd = args[0];
                const msg = args[1].toInt32();
                const wParam = args[2].toInt32();
                if (STUDIAI_HWNDS.has(hwnd.toString()) &&
                    (msg === 0x0010 ||
                     (msg === 0x0112 && (wParam === 0xF060 || wParam === 0xF020)))) {
                    this.block = true;
                    console.log("[AntiControl] Blocked SendMessageW to StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(0);
            }
        });
        console.log("[AntiControl] Hooked user32.SendMessageW");
    }

    // SetWindowPos: 学习通可能用 SetWindowPos(hwnd, HWND_NOTOPMOST) 取消置顶
    const setWinPos = Module.findExportByName("user32.dll", "SetWindowPos");
    if (setWinPos) {
        Interceptor.attach(setWinPos, {
            onEnter(args) {
                const hwnd = args[0];
                const hWndInsertAfter = args[1];
                // HWND_NOTOPMOST = -2, HWND_BOTTOM = 1
                if (STUDIAI_HWNDS.has(hwnd.toString()) &&
                    (hWndInsertAfter.toInt32() === -2 || hWndInsertAfter.toInt32() === 1)) {
                    this.block = true;
                    this.originalArgs = args;
                    console.log("[AntiControl] Blocked SetWindowPos HWND_NOTOPMOST/BOTTOM on StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) {
                    // 强制改回 HWND_TOPMOST
                    const hwnd = this.originalArgs[0];
                    const newArgs = [hwnd, ptr("-1"), this.originalArgs[2], this.originalArgs[3], this.originalArgs[4], this.originalArgs[5], this.originalArgs[6]];
                    // 这里无法直接修改 retval，但可以在 onLeave 后立即重新调用 SetWindowPos
                    Module.findExportByName("user32.dll", "SetWindowPos")(hwnd, ptr("-1"), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                }
            }
        });
        console.log("[AntiControl] Hooked user32.SetWindowPos");
    }
}

// ========== 4. 对抗进程检测 ==========
function hookProcessDetection() {
    // is-running 包最终调用 OpenProcess/EnumProcesses
    const openProcess = Module.findExportByName("kernel32.dll", "OpenProcess");
    if (openProcess) {
        Interceptor.attach(openProcess, {
            onEnter(args) {
                const dwDesiredAccess = args[0].toInt32();
                const dwProcessId = args[2].toInt32();
                // PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
                if (dwDesiredAccess === 0x1000) {
                    try {
                        const proc = Process.getProcessById(dwProcessId);
                        if (proc.name === "StudiaAI" || proc.name === "StudiaAI.exe") {
                            this.block = true;
                            console.log("[AntiControl] Blocked OpenProcess on StudiaAI process");
                        }
                    } catch (e) { }
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(ptr("0"));
            }
        });
        console.log("[AntiControl] Hooked kernel32.OpenProcess");
    }
}

// ========== 5. 对抗屏幕捕获/录屏 ==========
function hookScreenCapture() {
    // node-screenshots / @cx/screen-record 最终调用 GraphicsCapture / BitBlt / IDXGIOutputDuplication
    // 拦截 DwmGetWindowAttribute (用于缩略图)
    const dwmGetAttr = Module.findExportByName("dwmapi.dll", "DwmGetWindowAttribute");
    if (dwmGetAttr) {
        Interceptor.attach(dwmGetAttr, {
            onEnter(args) {
                const hwnd = args[0];
                const dwAttribute = args[1].toInt32();
                // DWMWA_CLOAK = 14, DWMWA_HAS_ICONIC_BITMAP = 10, DWMWA_FORCE_ICONIC_REPRESENTATION = 11
                if (STUDIAI_HWNDS.has(hwnd.toString()) && dwAttribute >= 10 && dwAttribute <= 14) {
                    this.block = true;
                    console.log("[AntiControl] Blocked DwmGetWindowAttribute on StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(ptr("-2147024809")); // E_INVALIDARG
            }
        });
        console.log("[AntiControl] Hooked dwmapi.DwmGetWindowAttribute");
    }

    // PrintWindow: 窗口打印/捕获
    const printWindow = Module.findExportByName("user32.dll", "PrintWindow");
    if (printWindow) {
        Interceptor.attach(printWindow, {
            onEnter(args) {
                const hwnd = args[0];
                if (STUDIAI_HWNDS.has(hwnd.toString())) {
                    this.block = true;
                    console.log("[AntiControl] Blocked PrintWindow on StudiaAI hwnd:", hwnd);
                }
            },
            onLeave(retval) {
                if (this.block) retval.replace(0);
            }
        });
        console.log("[AntiControl] Hooked user32.PrintWindow");
    }
}

// ========== 6. RPC 导出供 C# 调用 ==========
rpc.exports = {
    registerHwnd: function(hwndStr) {
        registerStudiaHwnd(hwndStr);
        return "ok";
    },
    unregisterHwnd: function(hwndStr) {
        unregisterStudiaHwnd(hwndStr);
        return "ok";
    },
    hookAll: function() {
        hookCompileExt();
        hookCxHelperExt();
        hookUser32Messages();
        hookProcessDetection();
        hookScreenCapture();
        return "all hooks installed";
    }
};

// ========== 自动安装 ==========
// 等待模块加载后自动 hook
setTimeout(() => {
    hookCompileExt();
    hookCxHelperExt();
    hookUser32Messages();
    hookProcessDetection();
    hookScreenCapture();
}, 2000);

// 也监听模块加载事件
Process.observeModule({
    onLoad: function(mod) {
        if (mod.name === "CompileExt.node") {
            setTimeout(hookCompileExt, 500);
        } else if (mod.name === "CxHelperExt.node") {
            setTimeout(hookCxHelperExt, 500);
        }
    }
});

console.log("[StudiaAI] Frida bypass script loaded (anti-control enhanced)");