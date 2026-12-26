# VS MCP Server — Visual Studio 2022 17.12 포트

**한국어** · [English](README.md)

> Claude 같은 AI 어시스턴트가 [Model Context Protocol](https://modelcontextprotocol.io/)로 Visual Studio를 제어하게 해 주는 확장입니다. [CodingWithCalvin/VS-MCPServer](https://github.com/CodingWithCalvin/VS-MCPServer)를 Visual Studio 2022 **17.12**와 **.NET 9**에서 동작하도록 옮긴 개인 포트입니다.

![License](https://img.shields.io/badge/license-MIT-green)
![.NET](https://img.shields.io/badge/.NET-9-512BD4)
![Visual Studio](https://img.shields.io/badge/Visual%20Studio-2022%2017.12%2B-5C2D91)
![MCP](https://img.shields.io/badge/MCP-HTTP%20%7C%20SSE-7C3AED)

원본이 .NET 10과 Visual Studio SDK 17.14 계열로 올라가면서 17.12에서 빌드와 로드가 깨졌습니다. 이 포트는 도구 구성을 유지한 채 이를 해결합니다.

## 주요 기능

확장이 MCP 서버(기본 `http://localhost:5050`)를 띄우고 약 55개 도구를 제공합니다.

| 영역 | 도구 |
|---|---|
| 솔루션 | `solution_open/close/info`, `project_list/info`, `startup_project_get/set` |
| 문서 | `document_active/list/open/read/write/save/close/cleanup` |
| 편집기 | `editor_find/goto_line/insert/replace`, `selection_get/set` |
| 빌드 | `build_solution/project/status/cancel`, `clean_solution` |
| 탐색 | `find_references`, `goto_definition`, `symbol_document`, `symbol_workspace` |
| 디버거 | 시작/중지/중단/계속, 단계 실행, 중단점, 호출 스택, 지역 변수, 식 평가, 변수 설정, 상태 |
| 진단 | `errors_list`, `output_list_panes/read/write` |
| 창 | `toolwindow_show/hide`, `window_activate/list` |

### 이 포트의 변경점

- 서버·공유 라이브러리를 `net10.0`에서 `net9.0`으로 변경하고 `global.json`으로 .NET 9 SDK를 고정했습니다.
- Visual Studio SDK 패키지를 17.12 계열로 고정하고 VSIX 설치 대상을 17.12 이상으로 좁혔습니다.
- 명시적 VSIX 패키징 타깃과 스크립트(`VsixUtil`)를 추가하고 Visual Studio 제공 어셈블리는 페이로드에서 제외했습니다.
- 로드 호환을 위해 OpenTelemetry 의존성을 no-op 텔레메트리로 대체했습니다.
- 초기화 로그는 `%LOCALAPPDATA%\VS-MCPServer\extension-load.log`에 기록하며 VSIX 버전은 `1.0.2`입니다.

## 구조

```mermaid
flowchart LR
  client[MCP 클라이언트<br/>Claude Desktop / Claude Code] -- "HTTP :5050 (또는 레거시 SSE)" --> server[MCPServer.Server<br/>MCP 서버]
  server -- "Named Pipe<br/>JSON-RPC" --> vs[Visual Studio 확장<br/>도구 구현]
```

`src/` 아래 프로젝트: `CodingWithCalvin.MCPServer`(VSIX), `.Server`(MCP 서버), `.Shared`(RPC 계약), `.VS2022_17_0`(17.0 패키지 변형).

## 빠른 시작

```powershell
dotnet build src\CodingWithCalvin.MCPServer.slnx -c Release -m:1
# VSIX: src\CodingWithCalvin.MCPServer\bin\Release\VS-MCPServer.vsix
```

Visual Studio를 닫고 `.vsix`를 설치한 뒤 **Tools > MCP Server > Start Server**로 서버를 시작합니다(자동 시작 설정 가능). MCP 클라이언트 설정:

```json
{
  "mcpServers": {
    "visualstudio": { "type": "http", "url": "http://localhost:5050" }
  }
}
```

레거시 SSE(`"type": "sse"`, `http://localhost:5050/sse`)도 지원합니다. 설정은 **Tools > Options > MCP Server**(자동 시작, 바인딩 주소 `localhost`, 포트 `5050`, 서버 이름, 로그 수준, 로그 보존 7일)에 있습니다. 설치·로드에 실패하면 기존 확장을 제거하고 Visual Studio를 완전히 종료한 뒤 재설치하고, 필요하면 컴포넌트 모델 캐시를 지우십시오.

## 요구 환경

- Visual Studio 2022 17.12 이상 및 빌드용 *Visual Studio extension development* 워크로드
- .NET 9 SDK(`global.json`)

## 라이선스 및 출처

MIT — [LICENSE](LICENSE) 참고. 원작 © 2025 Calvin Allen / Coding With Calvin([VS-MCPServer](https://github.com/CodingWithCalvin/VS-MCPServer)). 이 저장소는 포트이며 원본 프로젝트와 제휴 관계가 아닙니다.
