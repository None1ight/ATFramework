param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ForwardArgs
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$pythonScript = Join-Path $scriptDir "verify.py"

$python = $env:BATTLE_CONTENT_PYTHON
$prefixArgs = @()
if ([string]::IsNullOrWhiteSpace($python)) {
    $cmd = Get-Command python -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source -notmatch "WindowsApps") {
        $python = $cmd.Source
    }
    else {
        $cmd3 = Get-Command python3 -ErrorAction SilentlyContinue
        if ($cmd3 -and $cmd3.Source -notmatch "WindowsApps") {
            $python = $cmd3.Source
        }
        else {
            $py = Get-Command py -ErrorAction SilentlyContinue
            if ($py) {
                $python = $py.Source
                $prefixArgs = @("-3")
            }
            else {
                throw "找不到 Python 3；请安装 Python 3.9+ 或设置环境变量 BATTLE_CONTENT_PYTHON。"
            }
        }
    }
}

$env:PYTHONIOENCODING = "utf-8"
& $python @prefixArgs $pythonScript @ForwardArgs
exit $LASTEXITCODE
