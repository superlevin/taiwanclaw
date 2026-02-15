# TaiwanClaw 教學使用文件

本文件提供 TaiwanClaw 的完整安裝、設定、與使用教學。

## 目錄

1. [環境需求](#環境需求)
2. [安裝與建置](#安裝與建置)
3. [初始化](#初始化)
4. [設定 API Key](#設定-api-key)
5. [基本使用](#基本使用)
6. [Gateway 模式](#gateway-模式)
7. [LINE Webhook 整合](#line-webhook-整合)
8. [排程任務 (Cron)](#排程任務-cron)
9. [技能系統 (Skills)](#技能系統-skills)
10. [記憶系統](#記憶系統)
11. [心跳服務](#心跳服務)
12. [進階設定](#進階設定)
13. [環境變數覆蓋](#環境變數覆蓋)
14. [疑難排解](#疑難排解)

---

## 環境需求

- **作業系統**：Windows 10 / 11
- **.NET SDK**：8.0 或更新版本
- **API Key**：至少一個 LLM 提供者的 API Key（建議 OpenRouter）

### 確認 .NET SDK 版本

```powershell
dotnet --version
```

若尚未安裝，請至 https://dotnet.microsoft.com/download/dotnet/8.0 下載。

---

## 安裝與建置

### 1. 取得原始碼

```powershell
git clone <repo-url> taiwanclaw
cd taiwanclaw
```

### 2. 建置

```powershell
dotnet build src/TaiwanClaw/TaiwanClaw.csproj
```

建置成功後，執行檔位於：

```
src/TaiwanClaw/bin/Debug/net8.0/taiwanclaw.exe
```

### 3. 加入 PATH（選用）

將執行檔所在目錄加入系統 PATH，方便在任何位置使用：

```powershell
# 確認路徑
$exePath = Resolve-Path "src/TaiwanClaw/bin/Debug/net8.0"

# 加入當前 session 的 PATH
$env:PATH += ";$exePath"

# 永久加入（需以管理員執行）
[Environment]::SetEnvironmentVariable("PATH", $env:PATH + ";$exePath", "User")
```

或者使用 `dotnet run` 直接執行：

```powershell
dotnet run --project src/TaiwanClaw/TaiwanClaw.csproj -- <command>
```

---

## 初始化

首次使用前，執行 onboard 指令進行初始化：

```powershell
taiwanclaw onboard
```

這會在 `%USERPROFILE%\.taiwanclaw\` 建立以下結構：

```
~/.taiwanclaw/
├── config.json           # 設定檔
└── workspace/
    ├── AGENTS.md          # Agent 指令
    ├── SOUL.md            # 人格設定
    ├── USER.md            # 使用者偏好
    ├── IDENTITY.md        # 身份資訊
    ├── memory/
    │   └── MEMORY.md      # 長期記憶
    ├── skills/            # 技能目錄
    └── sessions/          # 對話歷史
```

---

## 設定 API Key

### 方法一：編輯 config.json

打開 `%USERPROFILE%\.taiwanclaw\config.json`，填入 API Key：

```json
{
  "providers": {
    "openrouter": {
      "api_key": "sk-or-v1-xxxxxxxx"
    }
  },
  "agents": {
    "defaults": {
      "model": "openai/gpt-4o-mini"
    }
  }
}
```

### 方法二：環境變數

```powershell
set TAIWANCLAW_AGENTS_DEFAULTS_MODEL=openai/gpt-4o-mini
```

### 支援的提供者

| 提供者 | API Base | 模型範例 |
|--------|----------|----------|
| OpenRouter | `https://openrouter.ai/api/v1` | `openai/gpt-4o-mini`, `anthropic/claude-sonnet-4-20250514` |
| OpenAI | `https://api.openai.com/v1` | `gpt-4o`, `gpt-4o-mini` |
| Anthropic | `https://api.anthropic.com/v1` | `claude-sonnet-4-20250514` |
| Gemini | `https://generativelanguage.googleapis.com/v1beta/openai` | `gemini-2.0-flash` |
| DeepSeek | `https://api.deepseek.com/v1` | `deepseek-chat` |
| Groq | `https://api.groq.com/openai/v1` | `llama-3.1-70b-versatile` |
| Zhipu | `https://open.bigmodel.cn/api/paas/v4` | `glm-4-flash` |

> **提示**：建議使用 OpenRouter，因為它可以透過單一 API Key 存取多家模型。

### 取得 OpenRouter API Key

1. 前往 https://openrouter.ai/keys
2. 建立帳號並登入
3. 點擊「Create Key」
4. 複製產生的 Key（格式為 `sk-or-v1-...`）
5. 貼入 config.json 的 `providers.openrouter.api_key`

---

## 基本使用

### 單次對話

```powershell
taiwanclaw agent -m "你好，請自我介紹"
```

### 互動模式

```powershell
taiwanclaw agent
```

進入互動模式後，直接輸入訊息即可對話。輸入 `exit` 或 `quit` 離開。

```
🦀 Interactive mode (type 'exit' to quit)

🦀 You: 請列出目前工作目錄的檔案
🦀 [回應內容]

🦀 You: exit
Goodbye!
```

### 指定 Session

不同的 session key 會保留各自的對話歷史：

```powershell
# 使用名為 "project-a" 的 session
taiwanclaw agent -s "project-a" -m "我們正在開發一個購物網站"

# 下次繼續同一個 session
taiwanclaw agent -s "project-a" -m "上次討論到哪裡了？"
```

### Debug 模式

加上 `-d` 旗標可以看到載入的工具和技能數量：

```powershell
taiwanclaw agent -d -m "Hello"
```

### 查看系統狀態

```powershell
taiwanclaw status
```

輸出範例：

```
🦀 taiwanclaw Status
Version: 0.1.0
Runtime: .NET 8.0.x
Config: C:\Users\you\.taiwanclaw\config.json ✓
Workspace: C:\Users\you\.taiwanclaw\workspace ✓
Model: openai/gpt-4o-mini
OpenRouter API: ✓
OpenAI API: not set
...

Channels:
  LINE: disabled
```

---

## Gateway 模式

Gateway 是 TaiwanClaw 的長期運行模式，包含三個核心服務：

- **Cron 服務** — 定時執行排程任務
- **心跳服務** — 定期讀取 HEARTBEAT.md 觸發自動任務
- **Channel 管理** — 接收外部訊息（如 LINE）並回覆

### 啟動 Gateway

```powershell
taiwanclaw gateway
```

輸出範例：

```
📦 Agent Status:
  • Tools: 12 loaded
  • Skills: 2/3 available
✓ Cron service started
✓ Heartbeat service started
✓ Channels enabled: line
✓ Gateway started
Press Ctrl+C to stop
```

按 `Ctrl+C` 優雅關閉。

### 背景執行

若要在背景持續運行，可使用 Windows 的 Task Scheduler 或建立 Windows Service。

---

## LINE Webhook 整合

### 前置準備

1. **LINE Developers 帳號**：前往 https://developers.line.biz/ 註冊
2. **Messaging API Channel**：在 LINE Developers Console 建立
3. **ngrok 或反向代理**：將 localhost webhook 暴露到公網

### 步驟一：建立 LINE Channel

1. 登入 LINE Developers Console
2. 建立新的 Provider（若尚未有）
3. 建立 Messaging API Channel
4. 記下以下資訊：
   - **Channel Secret**（Basic settings 頁面）
   - **Channel Access Token**（Messaging API 頁面，點擊 Issue 產生）

### 步驟二：設定 config.json

```json
{
  "channels": {
    "line": {
      "enabled": true,
      "channel_secret": "YOUR_CHANNEL_SECRET",
      "channel_access_token": "YOUR_CHANNEL_ACCESS_TOKEN",
      "webhook_host": "localhost",
      "webhook_port": 18791,
      "webhook_path": "/webhook/line"
    }
  }
}
```

### 步驟三：設定 Webhook URL

#### 使用 ngrok（開發/測試用）

```powershell
# 安裝 ngrok（若尚未安裝）
# 前往 https://ngrok.com/download 下載

# 啟動 ngrok 轉發到 18791 port
ngrok http 18791
```

ngrok 會顯示一個公開 URL，例如 `https://abc123.ngrok.io`。

在 LINE Developers Console → Messaging API → Webhook settings：
- **Webhook URL**: `https://abc123.ngrok.io/webhook/line/`
- 啟用 **Use webhook**
- 點擊 **Verify** 測試連線

### 步驟四：啟動 Gateway

```powershell
taiwanclaw gateway
```

確認看到 `[line] LINE webhook listening on http://localhost:18791/webhook/line/`。

### 步驟五：測試

在 LINE App 中加入你的 Bot 為好友，發送訊息。Bot 會透過 Agent Loop 處理並回覆。

### 群組聊天

在群組中使用時，Bot 只會回應被 @mention 的訊息。將 Bot 加入群組後，用 `@BotName` 呼叫它：

```
@TaiwanClaw 今天天氣如何？
```

### 允許清單（選用）

限制只接受特定使用者的訊息：

```json
{
  "channels": {
    "line": {
      "allow_from": ["U1234567890abcdef", "C9876543210fedcba"]
    }
  }
}
```

`allow_from` 可填入 LINE userId 或 groupId。留空表示接受所有訊息。

### 訊息流程

```
LINE 使用者
  ↓ POST /webhook/line/
HttpListener 接收
  ↓ HMAC-SHA256 簽名驗證
ProcessEventAsync 解析訊息
  ↓
MessageBus.PublishInbound
  ↓
AgentLoop 處理（LLM + 工具呼叫）
  ↓
MessageBus.PublishOutbound
  ↓
ChannelManager 路由
  ↓ Reply API（免費，25 秒內）或 Push API（付費 fallback）
LINE 使用者收到回覆
```

---

## 排程任務 (Cron)

### 透過 CLI 管理

```powershell
# 列出所有排程
taiwanclaw cron list

# 新增：每 300 秒執行一次
taiwanclaw cron add -n "check-news" -m "搜尋今天的科技新聞並整理摘要" -e 300

# 新增：60 秒後執行一次（自動刪除）
taiwanclaw cron add -n "remind-me" -m "提醒我開會" -a 60

# 新增：使用 cron 表達式（每天早上 9 點）
taiwanclaw cron add -n "morning-report" -m "整理今日待辦事項" -c "0 9 * * *"

# 移除排程
taiwanclaw cron remove <job-id>

# 停用/啟用
taiwanclaw cron disable <job-id>
taiwanclaw cron enable <job-id>
```

### 透過 Agent 管理

在與 Agent 對話時，Agent 可以自己使用 cron 工具：

```
🦀 You: 每天下午 5 點提醒我下班
🦀 好的，我已建立排程任務，每天下午 5 點會提醒你。
```

### Cron 表達式格式

```
分 時 日 月 星期
┬  ┬  ┬  ┬  ┬
│  │  │  │  └── 0-6 (日-六)
│  │  │  └───── 1-12
│  │  └──────── 1-31
│  └─────────── 0-23
└────────────── 0-59
```

範例：
- `0 9 * * *` — 每天 09:00
- `*/30 * * * *` — 每 30 分鐘
- `0 9 * * 1-5` — 週一到週五 09:00
- `0 0 1 * *` — 每月 1 日 00:00

> **注意**：排程任務需要 Gateway 模式運行才會觸發。

---

## 技能系統 (Skills)

技能是可擴展的 Markdown 檔案，為 Agent 提供特定領域的知識和行為指引。

### 列出已安裝技能

```powershell
taiwanclaw skills list
```

### 查看技能內容

```powershell
taiwanclaw skills show <skill-name>
```

### 建立自訂技能

技能分為兩個層級：

- **工作區技能**：`~/.taiwanclaw/workspace/skills/<name>/SKILL.md`
- **全域技能**：`~/.taiwanclaw/skills/<name>/SKILL.md`

工作區技能優先於全域技能（可覆蓋同名技能）。

#### 範例：建立翻譯技能

```powershell
mkdir %USERPROFILE%\.taiwanclaw\workspace\skills\translator
```

建立 `SKILL.md`：

```markdown
---
name: translator
description: 專業翻譯助手
---

# 翻譯技能

你是一位專業的翻譯助手。

## 規則

- 保持原文的語氣和風格
- 專有名詞保留原文並在括號中標註翻譯
- 如果原文是中文，翻譯成英文；反之亦然
- 使用 read_file 和 write_file 工具處理文件翻譯

## 格式

翻譯結果以 Markdown 格式輸出。
```

---

## 記憶系統

TaiwanClaw 有兩層記憶機制：

### 長期記憶 (MEMORY.md)

位於 `~/.taiwanclaw/workspace/memory/MEMORY.md`。Agent 可以讀寫此檔案來保存跨 session 的重要資訊。

用途範例：
- 使用者偏好
- 專案筆記
- 常用指令

### 每日筆記

自動以日期分類儲存，格式為 `memory/YYYYMM/YYYYMMDD.md`。

Agent 可以透過工具附加內容到當日筆記，並讀取最近幾天的筆記作為上下文。

### 在對話中使用

```
🦀 You: 請記住我偏好使用 TypeScript
🦀 好的，我已將你的偏好記錄到長期記憶中。

🦀 You: 我之前有提到什麼偏好？
🦀 根據記憶，你偏好使用 TypeScript。
```

---

## 心跳服務

心跳服務每隔固定時間檢查 `~/.taiwanclaw/workspace/HEARTBEAT.md`。若檔案存在且有內容，內容會被送入 Agent Loop 處理。

### 設定

在 config.json 中設定：

```json
{
  "heartbeat": {
    "enabled": true,
    "interval": 30
  }
}
```

`interval` 單位為分鐘，最小值為 5 分鐘。

### 使用範例

建立 `HEARTBEAT.md`：

```markdown
每次心跳時執行以下任務：
1. 檢查 D:\projects\ 是否有新的 git commit
2. 如果有，記錄到今日筆記
```

> **注意**：心跳服務需要 Gateway 模式運行。

---

## 進階設定

### 完整 config.json 範例

```json
{
  "agents": {
    "defaults": {
      "workspace": "~/.taiwanclaw/workspace",
      "restrict_to_workspace": true,
      "model": "openai/gpt-4o-mini",
      "max_tokens": 8192,
      "temperature": 0.7,
      "context_window": 128000,
      "max_tool_iterations": 20
    }
  },
  "providers": {
    "openrouter": {
      "api_key": "sk-or-v1-..."
    },
    "openai": {
      "api_key": "sk-..."
    }
  },
  "tools": {
    "web": {
      "brave": {
        "enabled": false,
        "api_key": "",
        "max_results": 5
      },
      "duckduckgo": {
        "enabled": true,
        "max_results": 5
      }
    }
  },
  "channels": {
    "line": {
      "enabled": false,
      "channel_secret": "",
      "channel_access_token": "",
      "webhook_host": "localhost",
      "webhook_port": 18791,
      "webhook_path": "/webhook/line",
      "allow_from": []
    }
  },
  "heartbeat": {
    "enabled": true,
    "interval": 30
  }
}
```

### 設定欄位說明

| 欄位 | 預設值 | 說明 |
|------|--------|------|
| `agents.defaults.workspace` | `~/.taiwanclaw/workspace` | 工作區路徑 |
| `agents.defaults.restrict_to_workspace` | `true` | 限制檔案工具只能存取工作區 |
| `agents.defaults.model` | `gpt-4o-mini` | 預設 LLM 模型 |
| `agents.defaults.max_tokens` | `8192` | 最大輸出 token 數 |
| `agents.defaults.temperature` | `0.7` | 生成溫度（0-1） |
| `agents.defaults.context_window` | `128000` | 上下文視窗大小 |
| `agents.defaults.max_tool_iterations` | `20` | 工具呼叫最大迭代次數 |
| `heartbeat.interval` | `30` | 心跳間隔（分鐘） |
| `tools.web.duckduckgo.enabled` | `true` | 啟用 DuckDuckGo 搜尋 |
| `tools.web.brave.enabled` | `false` | 啟用 Brave 搜尋（需 API Key） |

---

## 環境變數覆蓋

所有設定都可以透過環境變數覆蓋（優先於 config.json）：

| 環境變數 | 對應設定 |
|----------|----------|
| `TAIWANCLAW_AGENTS_DEFAULTS_MODEL` | `agents.defaults.model` |
| `TAIWANCLAW_AGENTS_DEFAULTS_WORKSPACE` | `agents.defaults.workspace` |
| `TAIWANCLAW_CHANNELS_LINE_ENABLED` | `channels.line.enabled` |
| `TAIWANCLAW_CHANNELS_LINE_CHANNEL_SECRET` | `channels.line.channel_secret` |
| `TAIWANCLAW_CHANNELS_LINE_CHANNEL_ACCESS_TOKEN` | `channels.line.channel_access_token` |
| `TAIWANCLAW_CHANNELS_LINE_WEBHOOK_HOST` | `channels.line.webhook_host` |
| `TAIWANCLAW_CHANNELS_LINE_WEBHOOK_PORT` | `channels.line.webhook_port` |
| `TAIWANCLAW_HEARTBEAT_ENABLED` | `heartbeat.enabled` |
| `TAIWANCLAW_HEARTBEAT_INTERVAL` | `heartbeat.interval` |

範例：

```powershell
# 臨時切換模型
set TAIWANCLAW_AGENTS_DEFAULTS_MODEL=anthropic/claude-sonnet-4-20250514
taiwanclaw agent -m "Hello"
```

---

## 疑難排解

### 問題：「API request failed: Status: 401」

**原因**：API Key 無效或未設定。

**解決**：
1. 確認 config.json 中的 `api_key` 正確
2. 確認模型名稱與提供者匹配（例如 OpenRouter 的模型需加前綴 `openai/gpt-4o`）
3. 確認 API Key 有足夠額度

### 問題：「API base not configured」

**原因**：找不到對應模型的提供者 API base URL。

**解決**：
1. 確認 config.json 中有設定對應提供者的 `api_key`
2. 若使用自訂提供者，需額外設定 `api_base`

### 問題：LINE Webhook 無回應

**排查步驟**：
1. 確認 Gateway 正在運行且顯示 `LINE webhook listening`
2. 確認 ngrok 正在運行且 URL 正確
3. 在 LINE Developers Console 點擊 Verify 測試
4. 檢查 stderr 輸出是否有 `[line] Invalid webhook signature`
5. 確認 Channel Secret 和 Channel Access Token 正確

### 問題：「HttpListener failed to start」

**原因**：Port 被占用或需要權限。

**解決**：
1. 改用其他 port（修改 `webhook_port`）
2. 若使用非 localhost 位址，需以管理員身份執行：
   ```powershell
   netsh http add urlacl url=http://+:18791/webhook/line/ user=Everyone
   ```

### 問題：Agent 回覆速度很慢

**可能原因**：
1. 模型太大 — 嘗試改用較小的模型（如 `gpt-4o-mini`）
2. 工具迭代太多 — 降低 `max_tool_iterations`
3. 網路延遲 — 嘗試使用不同的提供者

### 問題：檔案操作被拒絕 (Path outside workspace)

**原因**：`restrict_to_workspace` 為 `true`，Agent 只能存取工作區內的檔案。

**解決**：
1. 將需要操作的檔案放入工作區
2. 或設定 `restrict_to_workspace` 為 `false`（注意安全風險）

### 查看詳細日誌

TaiwanClaw 的日誌輸出到 stderr，可用以下方式查看：

```powershell
# 同時顯示 stdout 和 stderr
taiwanclaw agent -m "test" 2>&1

# 將 stderr 導向檔案
taiwanclaw gateway 2> taiwanclaw.log
```

---

## 內建工具一覽

Agent 在對話中可自動使用以下工具：

| 工具 | 說明 | 範例用途 |
|------|------|----------|
| `read_file` | 讀取檔案 | 「讀取 config.json 的內容」 |
| `write_file` | 寫入檔案 | 「建立一個 hello.py」 |
| `edit_file` | 編輯檔案（搜尋取代） | 「把 function 名稱改成 xxx」 |
| `append_file` | 附加內容到檔案 | 「在 TODO.md 加一條待辦」 |
| `list_dir` | 列出目錄 | 「列出目前目錄的檔案」 |
| `exec` | 執行 PowerShell 指令 | 「執行 git status」 |
| `web_search` | 搜尋網頁 | 「搜尋 Python 3.12 新功能」 |
| `web_fetch` | 取得網頁內容 | 「讀取這個網址的內容」 |
| `message` | 發送訊息 | 由 Agent 主動發送至指定 channel |
| `cron` | 管理排程 | 「每小時提醒我喝水」 |
| `spawn` | 非同步子代理 | 委派長時間任務 |
| `subagent` | 同步子代理 | 委派子任務並等待結果 |

---

## 常見使用情境

### 作為程式助手

```
🦀 You: 幫我寫一個 Python 程式，讀取 CSV 檔案並計算平均值
```

### 作為資訊搜尋助手

```
🦀 You: 搜尋最新的 .NET 9 有什麼新功能
```

### 作為檔案管理助手

```
🦀 You: 列出工作區的所有 .md 檔案，並整理成索引
```

### 作為排程助手（需 Gateway 模式）

```
🦀 You: 每天早上 8 點搜尋台灣股市新聞並整理摘要給我
```

### 作為 LINE 聊天機器人（需 Gateway + LINE 設定）

在 LINE 中直接對話，Bot 會利用所有內建工具回覆你的需求。
