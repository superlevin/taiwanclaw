# TaiwanClaw

Windows 專用的個人 AI 助手，從 [PicoClaw](https://github.com/sipeed/picoclaw) (Go) 移植至 .NET 8 (C#)。

## 功能

- **Agent Loop** — 多輪推理 + 工具呼叫迴圈，最多 20 次迭代
- **12 個內建工具** — 檔案系統 (5)、Shell、Web (2)、訊息、Cron、子代理 (2)
- **多 LLM 提供者** — OpenRouter、OpenAI、Anthropic、Gemini、Zhipu、Groq、DeepSeek
- **Session 管理** — 對話歷史持久化 + 自動摘要
- **記憶系統** — 長期記憶 (MEMORY.md) + 每日筆記
- **Cron 排程** — 一次性 / 週期性 / Cron 表達式排程
- **心跳服務** — 定期檢查 HEARTBEAT.md 自動觸發
- **技能系統** — 可擴展的 SKILL.md 框架，workspace + global 雙層載入
- **子代理** — SpawnTool (非同步) + SubagentTool (同步) 任務委派
- **LINE Webhook** — LINE Messaging API 整合，支援 1:1 與群組聊天

## 快速開始

### 環境需求

- .NET 8.0 SDK 或更新版本
- Windows 10/11

### 建置

```bash
dotnet build src/TaiwanClaw/TaiwanClaw.csproj
```

### 初始化

```bash
taiwanclaw onboard
```

這會在 `~/.taiwanclaw/` 建立：
- `config.json` — 設定檔（需手動填入 API Key）
- `workspace/` — 工作空間目錄
  - `AGENTS.md`, `SOUL.md`, `USER.md`, `IDENTITY.md` — 引導檔案
  - `memory/MEMORY.md` — 長期記憶

### 設定 API Key

編輯 `~/.taiwanclaw/config.json`，填入你的 API Key：

```json
{
  "providers": {
    "openrouter": { "api_key": "sk-or-..." }
  }
}
```

支援的提供者：OpenRouter、OpenAI、Anthropic、Gemini、Zhipu、Groq、DeepSeek。

也可以透過環境變數覆蓋：

```bash
set TAIWANCLAW_AGENTS_DEFAULTS_MODEL=gpt-4o
```

### 設定 LINE Webhook（選用）

在 [LINE Developers Console](https://developers.line.biz/) 建立 Messaging API channel，然後在 `config.json` 加入：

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

啟動 gateway 後，LINE webhook 會在 `http://localhost:18791/webhook/line/` 監聽。搭配 ngrok 或反向代理暴露給 LINE Platform。

### 使用

```bash
# 直接對話
taiwanclaw agent -m "Hello!"

# 互動模式
taiwanclaw agent

# 啟動 Gateway（Cron + 心跳服務）
taiwanclaw gateway

# 查看狀態
taiwanclaw status
```

## CLI 指令

| 指令 | 說明 |
|------|------|
| `onboard` | 初始化設定和工作空間 |
| `agent [-m msg] [-s session] [-d]` | 與 Agent 互動 |
| `gateway` | 啟動 Gateway（長期運行） |
| `status` | 顯示系統狀態 |
| `cron list\|add\|remove\|enable\|disable` | 管理排程任務 |
| `skills list\|show <name>` | 管理技能 |
| `version` | 顯示版本 |

## 內建工具

| 工具 | 說明 |
|------|------|
| `read_file` | 讀取檔案內容 |
| `write_file` | 寫入檔案 |
| `edit_file` | 搜尋取代編輯 |
| `append_file` | 附加內容至檔案 |
| `list_dir` | 列出目錄內容 |
| `exec` | 執行 PowerShell 指令 |
| `web_search` | 搜尋網頁（Brave / DuckDuckGo） |
| `web_fetch` | 取得網頁內容 |
| `message` | 發送訊息給使用者 |
| `cron` | 排程管理（Agent 可自主使用） |
| `spawn` | 生成非同步子代理 |
| `subagent` | 執行同步子代理 |

## 專案結構

```
src/TaiwanClaw/
├── Agent/          AgentLoop, ContextBuilder, MemoryStore
├── Bus/            MessageBus (System.Threading.Channels)
├── Channels/       IChannel, BaseChannel, ChannelManager
│   └── Line/       LineChannel, LineTypes
├── Config/         AppConfig + 所有設定類別
├── Cron/           CronService (Cronos NuGet)
├── Heartbeat/      HeartbeatService
├── Providers/      ILLMProvider, HttpProvider, ProviderFactory
├── Session/        SessionManager
├── Skills/         SkillsLoader
├── Tools/          12 個工具實作 + ToolRegistry + ToolLoop
└── Program.cs      CLI 入口點
```

## 與 PicoClaw 的差異

TaiwanClaw 是 PicoClaw 的 Windows 子集移植，**故意省略**了以下功能：

| 功能 | 原因 |
|------|------|
| 其他 Channel (Telegram, Discord, etc.) | 目前僅支援 LINE，其餘未移植 |
| 硬體工具 (I2C, SPI) | Windows 無 Linux 硬體介面 |
| 語音轉錄 | 依賴平台特定 API |
| 設備監控 (USB) | 未列入初期範圍 |
| OAuth 認證 | 使用 API Key 直接認證 |
| OpenClaw 遷移 | 無遷移來源 |

詳細技術文件請參閱 [ARCHITECTURE.md](ARCHITECTURE.md)。

## 授權

MIT License
