# TaiwanClaw 架構文件

本文件描述 TaiwanClaw 的內部架構、模組職責、資料流與設計決策。

---

## 1. 整體架構

```
┌─────────────────────────────────────────────────────────────┐
│                       Program.cs (CLI)                      │
│   onboard │ agent │ gateway │ status │ cron │ skills        │
└──────┬──────────┬───────────┬────────────────────────────────┘
       │          │           │
       ▼          ▼           ▼
┌──────────┐ ┌─────────┐ ┌───────────────────────────────────┐
│ Onboard  │ │AgentLoop│ │  Gateway (長期運行)                │
│ 初始化   │ │ 直接對話│ │CronService+Heartbeat+ChannelMgr  │
└──────────┘ └────┬────┘ └──────────┬────────────────────────┘
                  │                 │
                  ▼                 ▼
          ┌──────────────────────────────┐
          │         AgentLoop            │
          │  ContextBuilder + ToolLoop   │
          │  SessionManager + MemoryStore│
          └──────┬───────────────┬───────┘
                 │               │
                 ▼               ▼
         ┌──────────────┐ ┌───────────┐
         │ ToolRegistry │ │HttpProvider│
         │  12 個工具   │ │ OpenAI API│
         └──────────────┘ └───────────┘
                              ▲
                              │
         ┌────────────────────┴──────────────────┐
         │       ChannelManager                  │
         │  DispatchOutbound → IChannel.SendAsync│
         └────────────┬─────────────────────────┘
                      │
                      ▼
              ┌──────────────┐
              │ LineChannel  │
              │HttpListener  │
              │LINE Msg API  │
              └──────────────┘
```

### 核心設計原則

1. **單一 LLM 介面** — 所有 LLM 供應商共用 `ILLMProvider`，透過 OpenAI 相容 API 統一存取
2. **工具導向** — Agent 的所有操作皆透過工具系統，LLM 自主決策使用哪些工具
3. **Session 隔離** — 每個對話有獨立的歷史與摘要，支援並行處理
4. **安全沙箱** — 檔案和指令工具受 workspace 限制，搭配安全防護機制

---

## 2. 模組詳細說明

### 2.1 Agent/ — Agent 核心

#### AgentLoop.cs

Agent 的主控制迴圈，負責完整的對話生命週期：

```
使用者訊息 → BuildMessages → LLM呼叫 → 工具呼叫 → LLM呼叫 → ... → 最終回覆
```

**關鍵欄位：**

| 欄位 | 型別 | 預設值 | 說明 |
|------|------|--------|------|
| `_contextWindow` | int | 128,000 | 上下文窗口大小（token 估算用） |
| `_maxTokens` | int | 8,192 | 單次 LLM 輸出上限 |
| `_maxIterations` | int | 20 | 工具呼叫迴圈最大迭代次數 |
| `_temperature` | double | 0.7 | LLM 取樣溫度 |

**自動摘要機制：**

- 觸發條件：歷史超過 20 則訊息 **或** token 估計超過 `_contextWindow` 的 75%
- 使用 `ConcurrentDictionary<string, byte>` 防止同一 session 重複摘要
- 摘要完成後僅保留最近 4 則訊息，舊訊息壓縮為摘要文字
- 背景 Task 執行，不阻塞主對話流程

**入口方法：**

- `ProcessDirectAsync(content, sessionKey)` — CLI 直接對話
- `ProcessDirectWithChannelAsync(content, sessionKey, channel, chatID)` — 帶通道資訊的對話
- `RunAsync(ct)` — Gateway 模式，從 MessageBus 消費訊息

#### ContextBuilder.cs

建構發送給 LLM 的 system prompt，結構如下：

```
Identity (taiwanclaw 基本資訊)
├── 時間、Runtime、Workspace 路徑
├── Available Tools（從 ToolRegistry 動態生成）
└── Important Rules

Bootstrap Files（工作空間引導檔案）
├── AGENTS.md
├── SOUL.md
├── USER.md
└── IDENTITY.md

Skills（技能摘要清單）

Memory
├── Long-term Memory（MEMORY.md，最多 4000 字元）
└── Recent Daily Notes（最近 3 天）

Session Context
├── Channel / Chat ID
└── Previous Summary
```

#### MemoryStore.cs

管理兩層記憶系統：

| 層級 | 路徑 | 說明 |
|------|------|------|
| 長期記憶 | `memory/MEMORY.md` | 跨 session 的持久知識 |
| 每日筆記 | `memory/YYYYMM/YYYYMMDD.md` | 按日期組織的短期記錄 |

- `GetMemoryContext()` 回傳合併後的記憶內容（長期 + 最近 3 天）
- `AppendToday()` 自動建立日期標題和月份子目錄

### 2.2 Providers/ — LLM 供應商

#### ILLMProvider.cs

```csharp
public interface ILLMProvider
{
    Task<LLMResponse> ChatAsync(
        IReadOnlyList<LLMMessage> messages,
        IReadOnlyList<ToolDefinition>? tools,
        string model,
        Dictionary<string, object?>? options = null,
        CancellationToken ct = default);
    string GetDefaultModel();
}
```

#### HttpProvider.cs

所有供應商共用的 HTTP 客戶端，透過 OpenAI-compatible `/chat/completions` API 通訊。

**特殊處理：**

| 模型 | 處理方式 |
|------|---------|
| 含 `glm` 或 `o1` | 使用 `max_completion_tokens` 代替 `max_tokens` |
| 含 `kimi` + `k2` | 強制 `temperature = 1.0` |
| 含 `moonshot` 或 `nvidia` 前綴 | 移除前綴後發送 |

**回應解析：** `JsonElement` 遞迴轉換為 .NET 原生型別（string、long、double、bool、List、Dictionary）。

#### ProviderFactory.cs

根據模型名稱前綴（如 `openai/gpt-4o`）自動選擇供應商：

| 前綴 | 供應商 | API Base |
|------|--------|----------|
| `openai/` | OpenAI | `https://api.openai.com/v1` |
| `anthropic/` | Anthropic | `https://api.anthropic.com/v1` |
| `gemini/` | Gemini | `https://generativelanguage.googleapis.com/v1beta/openai` |
| `zhipu/` | Zhipu | `https://open.bigmodel.cn/api/paas/v4` |
| `groq/` | Groq | `https://api.groq.com/openai/v1` |
| `deepseek/` | DeepSeek | `https://api.deepseek.com/v1` |
| （無前綴） | OpenRouter | `https://openrouter.ai/api/v1` |

#### LLMTypes.cs

定義 LLM 通訊的資料型別：

- `LLMMessage` — 含 role、content、tool_calls、tool_call_id
- `LLMToolCall` — 工具呼叫結構（ID、函式名稱、參數）
- `LLMResponse` — 回應結構（內容、工具呼叫、finish_reason、usage）
- `ToolDefinition` / `ToolFunctionDef` — 工具定義的 JSON Schema

### 2.3 Tools/ — 工具系統

#### ToolRegistry.cs

工具的註冊中心，使用 `ConcurrentDictionary<string, ITool>` 存放所有工具實例。

```csharp
public interface ITool
{
    string Name { get; }
    string Description { get; }
    Dictionary<string, object?> Parameters { get; }
    Task<ToolResult> ExecuteAsync(Dictionary<string, object?> args, CancellationToken ct);
}

public interface IContextualTool : ITool
{
    void SetContext(string channel, string chatID);
}
```

`ToProviderDefs()` 將所有工具轉換為 OpenAI function calling 格式的 `ToolDefinition` 陣列。

#### SandboxedTool（基底類別）

提供 workspace 路徑解析與限制：

- `ResolvePath(path)` — 將相對路徑解析為絕對路徑
- `IsPathAllowed(path)` — 檢查路徑是否在 workspace 內
- `Restrict` 旗標控制是否啟用限制

#### 12 個內建工具

| 工具 | 類別 | 安全層級 | 說明 |
|------|------|---------|------|
| `read_file` | FileSystemTools | Sandboxed | 讀取檔案，自動偵測編碼 |
| `write_file` | FileSystemTools | Sandboxed | 寫入檔案，自動建立目錄 |
| `edit_file` | FileSystemTools | Sandboxed | 搜尋取代編輯 |
| `append_file` | FileSystemTools | Sandboxed | 附加內容至檔案末尾 |
| `list_dir` | FileSystemTools | Sandboxed | 列出目錄內容 |
| `exec` | ExecTool | Sandboxed + Guard | PowerShell 指令執行 |
| `web_search` | WebSearchTool | 無限制 | Brave / DuckDuckGo 搜尋 |
| `web_fetch` | WebFetchTool | 無限制 | HTTP GET 取得網頁內容 |
| `message` | MessageTool | Contextual | 透過 MessageBus 發送訊息 |
| `cron` | CronTool | 無限制 | LLM 可自主管理排程 |
| `spawn` | SpawnTool | Contextual | 生成非同步子代理 |
| `subagent` | SubagentTool | Contextual | 執行同步子代理 |

#### ExecTool 安全機制

```
指令 → GuardCommand() → ProcessStartInfo → PowerShell 執行
                │
                ├── DenyPatterns（8 個 Regex）
                │   rm -rf, del /f, format, dd, shutdown, fork bomb...
                │
                ├── AllowPatterns（可選白名單）
                │
                └── Workspace Restriction
                    ├── 路徑遍歷偵測（..\ 和 ../）
                    └── 絕對路徑檢查（必須在工作目錄內）
```

- 使用 `powershell.exe -NoProfile -NonInteractive -Command`
- stdout/stderr **並行讀取** (`Task.WhenAll`) 避免 deadlock
- 輸出截斷上限：10,000 字元
- 預設逾時：60 秒

#### ToolLoop.cs

可重用的 LLM 迭代引擎，由子代理系統使用：

```csharp
public static async Task<ToolLoopResult> RunAsync(
    ToolLoopConfig config,    // Provider + Model + Tools + MaxIterations
    List<LLMMessage> messages,
    string channel, string chatID,
    CancellationToken ct)
```

獨立於 AgentLoop，不包含 session 管理或摘要邏輯，適合輕量級的子代理執行。

#### SubagentTools.cs

**SubagentManager** — 子代理任務的生命週期管理器：

| 方法 | 說明 |
|------|------|
| `Spawn()` | 建立背景任務，透過 `Task.Run` 非同步執行 |
| `RunSyncAsync()` | 等待子代理完成並返回結果 |
| `GetTask()` / `ListTasks()` | 查詢任務狀態 |

- 非同步子代理完成後透過 MessageBus 公告結果
- 共用父 Agent 的 ToolRegistry（透過 `SetTools()`）

### 2.4 Bus/ — 訊息匯流排

使用 `System.Threading.Channels` 實作的訊息匯流排：

```
InboundMessage  ──→ Channel<InboundMessage>  ──→ AgentLoop (消費)
AgentLoop (發布) ──→ Channel<OutboundMessage> ──→ 外部訂閱
```

- Bounded channel，容量 100
- 非阻塞寫入（`TryWrite`），非同步讀取（`ReadAsync`）
- `InboundMessage` 包含 Channel、SenderID、ChatID、Content、SessionKey
- `OutboundMessage` 包含 Channel、ChatID、Content

### 2.5 Channels/ — 通道系統

#### IChannel.cs

通道介面與基底類別，對應 PicoClaw 的 `channels/base.go`：

```csharp
public interface IChannel
{
    string Name { get; }
    bool IsRunning { get; }
    bool IsAllowed(string senderID);
    Task StartAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    Task SendAsync(OutboundMessage msg, CancellationToken ct);
}
```

`BaseChannel` 提供：
- Allowlist 驗證（支援 compound ID `123|username` 格式）
- `HandleMessage()` 建構 InboundMessage 並發布到 MessageBus

#### ChannelManager.cs

管理所有 channel 的生命週期和 outbound 訊息路由：

- `InitChannels()` — 依 config 初始化已啟用的 channel
- `StartAllAsync()` — 啟動所有 channel + outbound dispatch 背景 Task
- `DispatchOutboundAsync()` — 消費 OutboundMessage，跳過內部通道 (cli/system/cron/heartbeat/subagent)，路由到對應 IChannel
- `StopAllAsync()` — 優雅關閉所有 channel

#### Line/LineChannel.cs

LINE Messaging API 完整實作：

**Inbound（接收）：**

```
LINE Webhook POST → HttpListener
  → VerifySignature (HMAC-SHA256, constant-time)
  → ProcessEventAsync（只處理 "message" 類型）
  → 群組聊天：@mention 偵測 + 移除 mention 文字
  → 快取 replyToken (25s 過期) + quoteToken
  → BaseChannel.HandleMessage → MessageBus
```

**Outbound（發送）：**

```
ChannelManager.DispatchOutbound → LineChannel.SendAsync
  → 嘗試 Reply API (免費，replyToken < 25s)
  → 失敗 fallback 到 Push API
  → 支援 quoteToken 引用回覆
```

**安全機制：**
- `X-Line-Signature` HMAC-SHA256 驗證（`CryptographicOperations.FixedTimeEquals`）
- Request body 大小限制 1MB
- Allowlist 存取控制

**LINE API 端點：**

| 端點 | 用途 |
|------|------|
| `/v2/bot/info` | 取得 bot 資訊（啟動時） |
| `/v2/bot/message/reply` | Reply API（免費） |
| `/v2/bot/message/push` | Push API（計費） |
| `/v2/bot/chat/loading/start` | 顯示載入動畫 |

#### Line/LineTypes.cs

LINE webhook 事件的 JSON 反序列化型別（LineEvent、LineSource、LineMessage、LineMentionee）。

### 2.6 Session/ — 對話管理

`SessionManager` 使用 `ConcurrentDictionary<string, SessionData>` 管理所有 session。

**Session 生命週期：**

```
GetOrLoad(key) → 從檔案載入或建立新 session
    ↓
AddMessage() → 加入 user/assistant/tool 訊息
    ↓
Save() → 序列化為 JSON 寫入 sessions/{key}.json
    ↓
TruncateHistory() → 摘要後只保留最近 N 則
```

- 所有操作以 `lock(session)` 保護執行緒安全
- Session key 作為檔名，自動移除無效字元

### 2.6 Config/ — 設定

`config.json` 結構：

```json
{
  "agents": {
    "defaults": {
      "workspace": "~/.taiwanclaw/workspace",
      "restrict_to_workspace": true,
      "model": "gpt-4o-mini",
      "max_tokens": 8192,
      "context_window": 128000,
      "temperature": 0.7,
      "max_tool_iterations": 20
    }
  },
  "providers": {
    "openrouter": { "api_key": "", "api_base": "" },
    "openai": { "api_key": "" },
    "anthropic": { "api_key": "" }
  },
  "tools": {
    "web": {
      "brave": { "enabled": false, "api_key": "" },
      "duckduckgo": { "enabled": true, "max_results": 5 }
    }
  },
  "channels": {
    "line": {
      "enabled": false,
      "channel_secret": "",
      "channel_access_token": "",
      "webhook_host": "localhost",
      "webhook_port": 18791,
      "webhook_path": "/webhook/line"
    }
  },
  "heartbeat": { "enabled": true, "interval": 30 },
  "gateway": { "host": "0.0.0.0", "port": 18790 }
}
```

**環境變數覆蓋：**

| 環境變數 | 對應設定 |
|---------|---------|
| `TAIWANCLAW_AGENTS_DEFAULTS_MODEL` | 預設模型 |
| `TAIWANCLAW_AGENTS_DEFAULTS_WORKSPACE` | 工作空間路徑 |
| `TAIWANCLAW_HEARTBEAT_ENABLED` | 心跳服務開關 |
| `TAIWANCLAW_HEARTBEAT_INTERVAL` | 心跳間隔（秒） |
| `TAIWANCLAW_CHANNELS_LINE_ENABLED` | LINE 通道開關 |
| `TAIWANCLAW_CHANNELS_LINE_CHANNEL_SECRET` | LINE Channel Secret |
| `TAIWANCLAW_CHANNELS_LINE_CHANNEL_ACCESS_TOKEN` | LINE Channel Access Token |
| `TAIWANCLAW_CHANNELS_LINE_WEBHOOK_HOST` | LINE Webhook 監聽地址 |
| `TAIWANCLAW_CHANNELS_LINE_WEBHOOK_PORT` | LINE Webhook 監聽埠號 |

### 2.8 Cron/ — 排程服務

支援三種排程方式：

| Kind | 說明 | 範例 |
|------|------|------|
| `at` | 一次性，絕對時間戳 | 10 秒後執行 |
| `every` | 週期性，毫秒間隔 | 每 300,000ms（5 分鐘） |
| `cron` | Cron 表達式（Cronos） | `0 9 * * *`（每天 09:00） |

- `Timer` 每 30 秒 tick 一次（首次延遲 10 秒）
- `DeleteAfterRun` 支援一次性任務執行後自動刪除
- 排程狀態持久化至 `cron/jobs.json`
- 支援時區設定（`TZ` 欄位，使用 `TimeZoneInfo.FindSystemTimeZoneById`）

### 2.9 Heartbeat/ — 心跳服務

定期檢查 `{workspace}/HEARTBEAT.md` 檔案：

- 若檔案存在且有內容 → 讀取內容作為 prompt 發送給 AgentLoop → 清空檔案
- 預設間隔：30 秒
- 用途：外部程式可寫入 HEARTBEAT.md 來觸發 Agent 執行

### 2.10 Skills/ — 技能系統

技能是以目錄結構定義的可擴展框架：

```
skills/
├── my-skill/
│   └── SKILL.md      ← 技能定義（含 frontmatter）
└── another-skill/
    └── SKILL.md
```

**載入順序：** Global (`~/.taiwanclaw/skills/`) → Workspace (`{workspace}/skills/`)，workspace 優先覆蓋。

**SKILL.md frontmatter 格式：**

```markdown
---
name: "My Skill"
description: "What this skill does"
---

(技能指令內容)
```

- `BuildSkillsSummary()` 生成技能清單供 system prompt 使用
- `LoadSkillsForContext()` 按名稱載入指定技能的完整內容
- `StripFrontmatter()` 載入時自動移除 YAML 前置資料

---

## 3. 資料流

### 3.1 CLI 直接對話

```
User Input
    │
    ▼
Program.cs (agent command)
    │
    ▼
AgentLoop.ProcessDirectAsync()
    │
    ├── SessionManager.GetHistory()
    ├── ContextBuilder.BuildMessages()
    │       ├── BuildSystemPrompt()
    │       │       ├── Identity + Bootstrap Files
    │       │       ├── Skills Summary
    │       │       └── Memory Context
    │       └── History + Summary + User Message
    │
    ▼
RunLLMIterationAsync() ← 最多 20 次迭代
    │
    ├── HttpProvider.ChatAsync()
    │       └── POST /chat/completions
    │
    ├── 若有 tool_calls:
    │       ├── ToolRegistry.ExecuteAsync()
    │       ├── 加入 tool result 訊息
    │       └── 回到 LLM 呼叫
    │
    └── 若無 tool_calls:
            └── 返回最終回覆
    │
    ▼
SessionManager.Save()
MaybeSummarize()
    │
    ▼
Console 輸出
```

### 3.2 Gateway 模式

```
LINE Webhook ──→ LineChannel ──→ MessageBus (Inbound)
                                      │
                    ┌──────────────┐   │
                    │  CronService │───┼── Tick() ──→ AgentLoop
                    │  (每30秒)    │   │
                    └──────────────┘   │
                    ┌──────────────┐   │
                    │HeartbeatSvc  │───┼── Check() ──→ AgentLoop
                    │(HEARTBEAT.md)│   │
                    └──────────────┘   ▼
                    ┌──────────────┐
MessageBus ────────→│  AgentLoop   │────→ MessageBus (Outbound)
(Inbound)           │  .RunAsync() │            │
                    └──────────────┘            ▼
                                    ┌───────────────────┐
                                    │  ChannelManager    │
                                    │DispatchOutbound()  │
                                    └────────┬──────────┘
                                             │
                                             ▼
                                    ┌──────────────┐
                                    │ LineChannel   │
                                    │Reply/Push API │
                                    └──────────────┘
```

---

## 4. 與 PicoClaw (Go) 的架構差異

| 面向 | PicoClaw (Go) | TaiwanClaw (C#) |
|------|--------------|-----------------|
| 並行模型 | Goroutine + Channel | async/await + System.Threading.Channels |
| JSON 處理 | encoding/json + gjson | System.Text.Json |
| HTTP | net/http | HttpClient |
| 排程 | robfig/cron | Cronos NuGet |
| 訊息通道 | 9 通道（Telegram, Discord...） | LINE Webhook（IChannel 可擴展） |
| 檔案監控 | fsnotify | Timer 輪詢 (Heartbeat) |
| 安全 | string.Contains 檢查 | Regex 編譯式比對 |
| 子代理 | goroutine spawn | Task.Run + ToolLoop |

**故意省略的功能：**

- 其他 Channel（Telegram、Discord、Slack 等 8 個通訊通道，LINE 已移植）
- 硬體工具（I2C、SPI、GPIO）
- 語音轉錄（Whisper）
- 設備監控（USB）
- OAuth 認證流程
- OpenClaw 遷移工具
- 完整 logger（使用 Console.Error.WriteLine）

---

## 5. 外部依賴

| 套件 | 版本 | 用途 |
|------|------|------|
| Cronos | NuGet | Cron 表達式解析 |

其餘全部使用 .NET 8 標準程式庫：

- `System.Text.Json` — JSON 序列化
- `System.Net.Http` — HTTP 客戶端
- `System.Threading.Channels` — 訊息佇列
- `System.Collections.Concurrent` — 執行緒安全集合
- `System.Text.RegularExpressions` — 正規表達式
- `System.Diagnostics.Process` — 外部程式執行

---

## 6. 目錄結構

```
src/TaiwanClaw/
├── Agent/
│   ├── AgentLoop.cs         主控制迴圈 + 摘要邏輯
│   ├── ContextBuilder.cs    System prompt 建構
│   └── MemoryStore.cs       長期記憶 + 每日筆記
├── Bus/
│   └── MessageBus.cs        System.Threading.Channels 訊息匯流排
├── Channels/
│   ├── IChannel.cs          通道介面 + BaseChannel 基底
│   ├── ChannelManager.cs    通道管理 + outbound dispatch
│   └── Line/
│       ├── LineChannel.cs   LINE Messaging API 實作
│       └── LineTypes.cs     LINE webhook JSON 型別
├── Config/
│   └── AppConfig.cs         設定載入、預設值、環境變數覆蓋
├── Cron/
│   └── CronService.cs       排程服務 (at/every/cron)
├── Heartbeat/
│   └── HeartbeatService.cs  檔案監控觸發服務
├── Providers/
│   ├── ILLMProvider.cs      LLM 供應商介面
│   ├── HttpProvider.cs      HTTP 實作（OpenAI-compatible）
│   ├── ProviderFactory.cs   供應商工廠
│   └── LLMTypes.cs          LLM 通訊型別
├── Session/
│   └── SessionManager.cs    對話歷史持久化
├── Skills/
│   └── SkillsLoader.cs      技能載入 (global + workspace)
├── Tools/
│   ├── ITool.cs             工具介面 + SandboxedTool 基底
│   ├── ToolRegistry.cs      工具註冊與執行
│   ├── ToolHelpers.cs       參數解析輔助
│   ├── FileSystemTools.cs   5 個檔案系統工具
│   ├── ExecTool.cs          PowerShell 執行（含安全防護）
│   ├── WebTools.cs          web_search + web_fetch
│   ├── MessageTool.cs       訊息發送工具
│   ├── CronTool.cs          LLM 可用的排程管理
│   ├── ToolLoop.cs          子代理用的 LLM 迭代引擎
│   └── SubagentTools.cs     子代理管理 + spawn/subagent 工具
└── Program.cs               CLI 入口點（top-level statements）
```

---

## 7. 執行緒安全

| 元件 | 機制 | 說明 |
|------|------|------|
| ToolRegistry | `ConcurrentDictionary` | 工具可在任何執行緒註冊或查詢 |
| SessionManager | `ConcurrentDictionary` + `lock(session)` | 每個 session 獨立鎖 |
| MessageBus | `Channel<T>` (bounded) | 生產者-消費者模式，原生安全 |
| AgentLoop._summarizing | `ConcurrentDictionary` | 防止重複摘要的並發控制 |
| SubagentManager._tasks | `Dictionary` + `lock` | 任務清單的存取保護 |
| LineChannel._replyTokens | `ConcurrentDictionary` | Reply token 快取的並發存取 |

---

## 8. 安全模型

### 檔案系統沙箱

- `SandboxedTool` 基底類別強制所有路徑解析
- `restrict_to_workspace = true` 時，所有檔案操作限制在 workspace 內
- 相對路徑自動解析為 workspace 下的絕對路徑

### 指令執行沙箱

- 8 個 Regex 拒絕規則（rm -rf、format、shutdown 等）
- 可選白名單模式（`SetAllowPatterns()`）
- 路徑遍歷偵測（`../` 和 `..\`）
- 工作目錄外的絕對路徑攔截
- PowerShell `-NoProfile -NonInteractive` 隔離

### API 安全

- API Key 透過 config.json 或環境變數設定，不硬編碼
- HTTP 代理支援（可用於企業環境）
