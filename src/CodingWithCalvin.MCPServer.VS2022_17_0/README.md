# Visual Studio 2022 17.0 VSIX

This project builds a VSIX for Visual Studio 2022 versions `17.0` through `17.11`.
The main `CodingWithCalvin.MCPServer` project remains the VS 2022 `17.12+` build.

Build both the VS 17.0 compatibility VSIX and the VS 17.12+ VSIX with:

```powershell
dotnet build src\CodingWithCalvin.MCPServer.slnx -c Release
```

Output:

```text
src\CodingWithCalvin.MCPServer.VS2022_17_0\bin\Release\VS-MCPServer-VS2022-17.0.vsix
```
