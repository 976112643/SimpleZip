# 简单压缩（SimpleZip）发布脚本
# 版本号格式 YYYY.MM.DD.N；tag 为 vYYYY.MM.DD.N。
# 用法：
#   pwsh -File scripts\publish-release.ps1                  # 创建/校验本地 tag，已有 token/gh 时上传 GitHub/Gitee Release
#   pwsh -File scripts\publish-release.ps1 -DryRun          # 只打印将执行的步骤，不创建 tag、不访问网络
#   pwsh -File scripts\publish-release.ps1 -SkipGitHub      # 跳过 GitHub（例如只发布 Gitee）
#   pwsh -File scripts\publish-release.ps1 -SkipGitee       # 跳过 Gitee
#   pwsh -File scripts\publish-release.ps1 -SkipTag         # 不创建/校验本地 tag
#   pwsh -File scripts\publish-release.ps1 -SkipPushTag     # 不尝试 git push 标签
# 凭据只从环境变量或 Git 凭据管理器读取，不写入磁盘、不打印：
#   GITHUB_TOKEN  GitHub Personal Access Token（也可使用 gh auth login，或 Git 凭据管理器中 github.com 的 HTTPS 凭据）
#   GITEE_TOKEN   Gitee 私人令牌（需要 projects 权限；进程环境变量或用户级环境变量）
# 无环境 token 时，GitHub 会尝试通过 `git credential fill` 读取本机 Git 凭据管理器的 github.com 凭据，仅用于本次 REST 请求。
# 缺少 gh/token/凭据时只打印待执行步骤，不报错、不阻塞构建。
param(
    [string]$Version,
    [switch]$DryRun,
    [switch]$SkipTag,
    [switch]$SkipPushTag,
    [switch]$SkipGitHub,
    [switch]$SkipGitee
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $PSCommandPath) '..'))
$rel = Join-Path $root 'release'
$statePath = Join-Path $rel 'version-state.json'
$utf8 = New-Object Text.UTF8Encoding($false)
$githubRepo = '976112643/SimpleZip'
$giteeRepo = 'id0911/SimpleZip'

function Write-PendingBlock {
    param([string]$Title, [string[]]$Lines)
    Write-Host ""
    Write-Host "[待执行] $Title"
    foreach ($line in $Lines) { Write-Host ("  " + $line) }
}

function Get-ExpectedShaFromSums {
    param([string]$SumsPath, [string]$FileName)
    if (-not (Test-Path -LiteralPath $SumsPath)) { return $null }
    foreach ($line in (Get-Content -LiteralPath $SumsPath -Encoding UTF8)) {
        if ($line -match '^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$') {
            $name = $Matches[2].Trim()
            if ($name -eq $FileName) { return $Matches[1].ToLowerInvariant() }
        }
    }
    return $null
}

function Get-HttpErrorStatus {
    param($ErrorRecord)
    try {
        if ($ErrorRecord.Exception.Response) { return [int]$ErrorRecord.Exception.Response.StatusCode }
    } catch { }
    return 0
}

function Remove-SecretText {
    param([string]$Text, [string]$Secret)
    if ([string]::IsNullOrEmpty($Text) -or [string]::IsNullOrEmpty($Secret)) { return $Text }
    return $Text.Replace($Secret, '***')
}

function Get-GitHubCredentialToken {
    # 通过 `git credential fill` 只读获取 github.com 的已存凭据；不输出、不落盘。
    # 使用非交互环境，避免凭据缺失时弹出登录窗口。
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = 'git'
        $psi.Arguments = 'credential fill'
        $psi.RedirectStandardInput = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
        $psi.EnvironmentVariables['GCM_INTERACTIVE'] = 'never'
        $p = [System.Diagnostics.Process]::Start($psi)
        try {
            $p.StandardInput.Write("protocol=https`nhost=github.com`n`n")
            $p.StandardInput.Close()
            $stdout = $p.StandardOutput.ReadToEnd()
            $stderr = $p.StandardError.ReadToEnd()
            if (-not $p.WaitForExit(10000)) {
                try { $p.Kill() } catch { }
                return $null
            }
            if ($p.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($stdout)) { return $null }
            $username = $null
            $password = $null
            foreach ($line in ($stdout -split "`r?`n")) {
                if ($line -match '^username=(.*)$') { $username = $Matches[1].Trim() }
                elseif ($line -match '^password=(.*)$') { $password = $Matches[1].Trim() }
            }
            if ([string]::IsNullOrWhiteSpace($password)) { return $null }
            if ($password -eq 'x-oauth-basic' -and $username) { return $username }
            return $password
        } finally {
            try { $p.Dispose() } catch { }
        }
    } catch {
        return $null
    }
}

function Invoke-GitHubTokenPublish {
    param([string]$Token, [string]$Repo, [string]$Tag, [string]$Version, [string]$NotesPath, [string[]]$Files)
    $headers = @{
        Authorization = "Bearer $Token"
        'User-Agent' = "SimpleZip-$Version"
        Accept = 'application/vnd.github+json'
    }
    $notes = [IO.File]::ReadAllText($NotesPath, [Text.Encoding]::UTF8)
    $release = $null
    try {
        $release = Invoke-RestMethod -Method Get -Uri "https://api.github.com/repos/$Repo/releases/tags/$Tag" -Headers $headers -TimeoutSec 30
    } catch {
        $code = Get-HttpErrorStatus $_
        if ($code -ne 404) { throw }
    }
    if ($release) {
        Write-Host "[GitHub] Release 已存在：$Tag"
        try {
            $patch = @{ name = "SimpleZip $Version"; body = $notes } | ConvertTo-Json -Depth 5
            $bytes = [Text.Encoding]::UTF8.GetBytes($patch)
            $release = Invoke-RestMethod -Method Patch -Uri "https://api.github.com/repos/$Repo/releases/$($release.id)" -Headers $headers -ContentType 'application/json; charset=utf-8' -Body $bytes -TimeoutSec 60
        } catch {
            Write-Warning ("[GitHub] 更新 Release 说明失败（继续上传资产）：" + (Remove-SecretText $_.Exception.Message $Token))
        }
    } else {
        $payload = @{ tag_name = $Tag; name = "SimpleZip $Version"; body = $notes; draft = $false; prerelease = $false } | ConvertTo-Json -Depth 5
        $bytes = [Text.Encoding]::UTF8.GetBytes($payload)
        $release = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$Repo/releases" -Headers $headers -ContentType 'application/json; charset=utf-8' -Body $bytes -TimeoutSec 60
        Write-Host "[GitHub] 已创建 Release：$Tag"
    }
    $releaseId = $release.id
    $existing = @{}
    try {
        $assets = Invoke-RestMethod -Method Get -Uri "https://api.github.com/repos/$Repo/releases/$releaseId/assets" -Headers $headers -TimeoutSec 30
        foreach ($a in @($assets)) { if ($a.name) { $existing[$a.name] = $a.id } }
    } catch {
        Write-Warning ("[GitHub] 读取已有资产列表失败：" + (Remove-SecretText $_.Exception.Message $Token))
    }
    Add-Type -AssemblyName System.Net.Http
    foreach ($file in $Files) {
        $name = Split-Path $file -Leaf
        if ($existing.ContainsKey($name)) {
            try {
                Invoke-RestMethod -Method Delete -Uri "https://api.github.com/repos/$Repo/releases/assets/$($existing[$name])" -Headers $headers -TimeoutSec 30 | Out-Null
            } catch {
                Write-Warning ("[GitHub] 删除旧资产 $name 失败（尝试覆盖上传）：" + (Remove-SecretText $_.Exception.Message $Token))
            }
        }
        $uploadUrl = "https://uploads.github.com/repos/$Repo/releases/$releaseId/assets?name=" + [Uri]::EscapeDataString($name)
        $client = New-Object System.Net.Http.HttpClient
        $client.Timeout = [TimeSpan]::FromMinutes(10)
        $stream = [IO.File]::OpenRead($file)
        try {
            $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, $uploadUrl)
            $request.Headers.TryAddWithoutValidation('Authorization', "Bearer $Token") | Out-Null
            $request.Headers.TryAddWithoutValidation('User-Agent', "SimpleZip-$Version") | Out-Null
            $request.Headers.TryAddWithoutValidation('Accept', 'application/vnd.github+json') | Out-Null
            $content = New-Object System.Net.Http.StreamContent($stream)
            $content.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue('application/octet-stream')
            $request.Content = $content
            $resp = $client.SendAsync($request).GetAwaiter().GetResult()
            if (-not $resp.IsSuccessStatusCode) {
                $respBody = ''
                try { $respBody = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult() } catch { }
                throw "HTTP $([int]$resp.StatusCode) $respBody"
            }
            Write-Host "[GitHub] 已上传资产：$name"
            $resp.Dispose()
            $content.Dispose()
            $request.Dispose()
        } finally {
            try { $stream.Dispose() } catch { }
            try { $client.Dispose() } catch { }
        }
    }
}

function Invoke-GiteePublish {
    param([string]$Token, [string]$Repo, [string]$Tag, [string]$Version, [string]$NotesPath, [string[]]$Files)
    $notes = [IO.File]::ReadAllText($NotesPath, [Text.Encoding]::UTF8)
    $releaseId = $null
    try {
        $existing = Invoke-RestMethod -Method Get -Uri "https://gitee.com/api/v5/repos/$Repo/releases/tags/$Tag`?access_token=$([Uri]::EscapeDataString($Token))" -TimeoutSec 30
        if ($existing -and $existing.id) { $releaseId = $existing.id; Write-Host "[Gitee] Release 已存在：$Tag" }
    } catch {
        $code = Get-HttpErrorStatus $_
        if ($code -ne 404) {
            Write-Warning ("[Gitee] 查询 Release 失败（尝试直接创建）：" + (Remove-SecretText $_.Exception.Message $Token))
        }
    }
    if (-not $releaseId) {
        $body = @{
            access_token = $Token
            tag_name = $Tag
            name = "SimpleZip $Version"
            body = $notes
            prerelease = $false
            target_commitish = 'master'
        }
        $created = Invoke-RestMethod -Method Post -Uri "https://gitee.com/api/v5/repos/$Repo/releases" -Body $body -ContentType 'application/x-www-form-urlencoded' -TimeoutSec 60
        if (-not $created -or -not $created.id) { throw 'Gitee 创建 Release 未返回 id' }
        $releaseId = $created.id
        Write-Host "[Gitee] 已创建 Release：$Tag"
    }
    Add-Type -AssemblyName System.Net.Http
    foreach ($file in $Files) {
        $name = Split-Path $file -Leaf
        $url = "https://gitee.com/api/v5/repos/$Repo/releases/$releaseId/attach_files?access_token=$([Uri]::EscapeDataString($Token))"
        $client = New-Object System.Net.Http.HttpClient
        $client.Timeout = [TimeSpan]::FromMinutes(10)
        $form = New-Object System.Net.Http.MultipartFormDataContent
        $stream = [IO.File]::OpenRead($file)
        try {
            $fileContent = New-Object System.Net.Http.StreamContent($stream)
            $form.Add($fileContent, 'file', $name)
            $resp = $client.PostAsync($url, $form).GetAwaiter().GetResult()
            if (-not $resp.IsSuccessStatusCode) {
                $respBody = ''
                try { $respBody = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult() } catch { }
                throw "HTTP $([int]$resp.StatusCode) $respBody"
            }
            Write-Host "[Gitee] 已上传资产：$name"
            $resp.Dispose()
        } finally {
            try { $form.Dispose() } catch { }
            try { $stream.Dispose() } catch { }
            try { $client.Dispose() } catch { }
        }
    }
}

# ---- 读取版本与产物 ----
if (-not $Version) {
    if (-not (Test-Path -LiteralPath $statePath)) { throw "未找到版本状态文件：$statePath" }
    $state = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
    $Version = [string]$state.version
}
if ($Version -notmatch '^\d{4}\.\d{2}\.\d{2}\.\d+$') { throw "无效版本号：$Version（应为 YYYY.MM.DD.N）" }
$tag = "v$Version"
$setupPath = Join-Path $rel "SimpleZip-Setup-$Version.exe"
$zipPath = Join-Path $rel "SimpleZip-$Version-win64.zip"
$sumsPath = Join-Path $rel 'SHA256SUMS.txt'
$notesPath = Join-Path $root 'docs\Release-README.txt'
$assets = @($setupPath, $zipPath, $sumsPath)

Write-Host "SimpleZip 发布：version=$Version tag=$tag"
foreach ($p in $assets) {
    if (-not (Test-Path -LiteralPath $p)) { throw "缺少发布产物：$p（请先运行 scripts\build.ps1）" }
}
if (-not (Test-Path -LiteralPath $notesPath)) {
    $notesPath = Join-Path $root 'docs\Release-README.template.txt'
    if (-not (Test-Path -LiteralPath $notesPath)) { throw "缺少发行说明文件：docs\Release-README.txt" }
}
foreach ($p in @($setupPath, $zipPath)) {
    $leaf = Split-Path $p -Leaf
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $p).Hash.ToLowerInvariant()
    $expected = Get-ExpectedShaFromSums $sumsPath $leaf
    if (-not $expected) {
        Write-Warning "SHA256SUMS.txt 中未找到 $leaf"
    } elseif ($expected -ne $actual) {
        Write-Warning "SHA256SUMS.txt 与本地文件不一致：$leaf expected=$expected actual=$actual"
    }
    Write-Host ("  {0}  {1}" -f $actual, $leaf)
}

# ---- git tag ----
if ($SkipTag) {
    Write-Host "[Tag] 已按参数跳过"
} else {
    $existingTag = $null
    try { $existingTag = & git -C $root rev-parse -q --verify "refs/tags/$tag" 2>$null } catch { }
    if ($DryRun) {
        if ($existingTag) { Write-Host "[DryRun][Tag] 已存在 $tag" }
        else { Write-Host "[DryRun][Tag] 将执行：git tag -a $tag -m `"SimpleZip $Version`"" }
    } elseif (-not $existingTag) {
        & git -C $root tag -a $tag -m "SimpleZip $Version"
        if ($LASTEXITCODE -eq 0) {
            Write-Host "[Tag] 已创建 $tag"
            $existingTag = & git -C $root rev-parse -q --verify "refs/tags/$tag" 2>$null
        } else {
            Write-Warning "[Tag] 创建失败，请手动执行：git tag -a $tag -m `"SimpleZip $Version`""
        }
    } else {
        Write-Host "[Tag] 已存在 $tag"
    }
    if ($existingTag) {
        $head = (& git -C $root rev-parse HEAD 2>$null)
        $tagCommit = (& git -C $root rev-list -n 1 $tag 2>$null)
        if ($head -and $tagCommit -and ($head.Trim() -ne $tagCommit.Trim())) {
            Write-Warning "[Tag] 标签 $tag 指向 $tagCommit，与当前 HEAD $head 不一致；发布内容对应当前工作区构建，如需重发请确认 tag 目标。"
        }
    }
    if (-not $SkipPushTag) {
        $remoteNames = @()
        try { $remoteNames = @(& git -C $root remote 2>$null) } catch { }
        $pushRemotes = @()
        foreach ($candidate in @('gitee', 'github', 'origin')) {
            if ($remoteNames -contains $candidate) { $pushRemotes += $candidate }
        }
        if ($pushRemotes.Count -eq 0) {
            Write-PendingBlock '推送标签' @("仓库未配置 gitee/github/origin 远程；配置后执行：git push gitee refs/tags/$tag、git push github refs/tags/$tag")
        } elseif ($DryRun) {
            foreach ($r in $pushRemotes) { Write-Host "[DryRun][Tag] 将执行：git push $r refs/tags/$tag" }
        } else {
            foreach ($r in $pushRemotes) {
                try {
                    & git -C $root push $r "refs/tags/$tag"
                    if ($LASTEXITCODE -eq 0) { Write-Host "[Tag] 已推送到 $r：$tag" }
                    else { Write-Warning "[Tag] 推送到 $r 失败，请手动执行：git push $r refs/tags/$tag" }
                } catch {
                    Write-Warning "[Tag] 推送到 $r 失败，请手动执行：git push $r refs/tags/$tag（$($_.Exception.Message)）"
                }
            }
        }
    }
}

# ---- 凭据解析（只从环境变量 / Git 凭据管理器读取，不打印、不落盘） ----
$githubToken = $env:GITHUB_TOKEN
if (-not $githubToken) { $githubToken = $env:GH_TOKEN }
if (-not $githubToken) { $githubToken = [Environment]::GetEnvironmentVariable('GITHUB_TOKEN', 'User') }
if (-not $githubToken) { $githubToken = [Environment]::GetEnvironmentVariable('GITHUB_TOKEN', 'Machine') }
$githubTokenSource = if ($githubToken) { 'GITHUB_TOKEN' } else { '' }
$ghCmd = Get-Command gh -ErrorAction SilentlyContinue

$giteeToken = $env:GITEE_TOKEN
if (-not $giteeToken) { $giteeToken = [Environment]::GetEnvironmentVariable('GITEE_TOKEN', 'User') }
if (-not $giteeToken) { $giteeToken = [Environment]::GetEnvironmentVariable('GITEE_TOKEN', 'Machine') }

# ---- GitHub Release ----
$releaseNotesCommands = @(
    "gh release create $tag --repo $githubRepo --title `"SimpleZip $Version`" --notes-file docs\Release-README.txt release\SimpleZip-Setup-$Version.exe release\SimpleZip-$Version-win64.zip release\SHA256SUMS.txt",
    "若 Release 已存在：gh release upload $tag --repo $githubRepo --clobber release\SimpleZip-Setup-$Version.exe release\SimpleZip-$Version-win64.zip release\SHA256SUMS.txt",
    "或设置环境变量 GITHUB_TOKEN，或在 Git 凭据管理器中保存 github.com 凭据（本脚本会通过 git credential fill 只读获取）后运行本脚本，使用 GitHub REST API 创建 Release 并上传资产"
)
if ($SkipGitHub) {
    Write-Host "[GitHub] 已按参数跳过"
} elseif ($DryRun) {
    Write-Host "[DryRun][GitHub] Release: https://github.com/$githubRepo/releases/tag/$tag"
    Write-Host "[DryRun][GitHub] 将上传：$(Split-Path $setupPath -Leaf), $(Split-Path $zipPath -Leaf), SHA256SUMS.txt"
    $dryGithubCredAvailable = [bool]$githubToken
    if (-not $ghCmd -and -not $dryGithubCredAvailable) {
        $credProbe = Get-GitHubCredentialToken
        if ($credProbe) {
            $dryGithubCredAvailable = $true
            $credProbe = $null
            Write-Host "[DryRun][GitHub] 检测到 Git 凭据管理器中的 github.com 凭据（仅检测，不打印）"
        }
    }
    if (-not $ghCmd -and -not $dryGithubCredAvailable) {
        Write-PendingBlock 'GitHub（缺少 gh、GITHUB_TOKEN 与 Git 凭据）' $releaseNotesCommands
    }
} else {
    $githubDone = $false
    if ($ghCmd) {
        try {
            $viewOutput = & gh release view $tag --repo $githubRepo 2>$null
            $exists = ($LASTEXITCODE -eq 0)
            if ($exists) {
                & gh release edit $tag --repo $githubRepo --title "SimpleZip $Version" --notes-file $notesPath | Out-Null
                if ($LASTEXITCODE -ne 0) { Write-Warning "[GitHub] 更新 Release 说明失败（继续上传资产）" }
                & gh release upload $tag --repo $githubRepo --clobber $setupPath $zipPath $sumsPath
                if ($LASTEXITCODE -ne 0) { throw "gh release upload 失败 (exit $LASTEXITCODE)" }
                Write-Host "[GitHub] 已上传资产到现有 Release：$tag"
            } else {
                & gh release create $tag --repo $githubRepo --title "SimpleZip $Version" --notes-file $notesPath $setupPath $zipPath $sumsPath
                if ($LASTEXITCODE -ne 0) { throw "gh release create 失败 (exit $LASTEXITCODE)" }
                Write-Host "[GitHub] 已创建 Release 并上传资产：$tag"
            }
            $githubDone = $true
        } catch {
            Write-Warning ("[GitHub] gh 发布失败：" + (Remove-SecretText $_.Exception.Message $githubToken))
        }
    }
    if (-not $githubDone -and -not $githubToken) {
        $credToken = Get-GitHubCredentialToken
        if ($credToken) {
            $githubToken = $credToken
            $githubTokenSource = 'Git 凭据管理器（git credential fill）'
            $credToken = $null
        }
    }
    if (-not $githubDone -and $githubToken) {
        try {
            Invoke-GitHubTokenPublish -Token $githubToken -Repo $githubRepo -Tag $tag -Version $Version -NotesPath $notesPath -Files $assets
            $githubDone = $true
            Write-Host "[GitHub] 已通过 $githubTokenSource REST API 发布：https://github.com/$githubRepo/releases/tag/$tag"
        } catch {
            Write-Warning ("[GitHub] token 发布失败：" + (Remove-SecretText $_.Exception.Message $githubToken))
        }
    }
    if (-not $githubDone) {
        Write-PendingBlock 'GitHub（缺少 gh、GITHUB_TOKEN 与 Git 凭据，未发布）' $releaseNotesCommands
    }
}

# ---- Gitee Release ----
$giteeCommands = @(
    "在 Gitee 仓库 https://gitee.com/$giteeRepo/releases 手动创建 Release：tag=$tag，标题=`"SimpleZip $Version`"，说明使用 docs\Release-README.txt",
    "上传资产：release\$(Split-Path $setupPath -Leaf)、release\$(Split-Path $zipPath -Leaf)、release\SHA256SUMS.txt",
    "或设置 GITEE_TOKEN（进程或用户级环境变量，需要 projects 权限）后重新运行本脚本，自动调用 Gitee OpenAPI 创建 Release 并 attach_files 上传"
)
if ($SkipGitee) {
    Write-Host "[Gitee] 已按参数跳过"
} elseif ($DryRun) {
    Write-Host "[DryRun][Gitee] Release: https://gitee.com/$giteeRepo/releases/tag/$tag"
    Write-Host "[DryRun][Gitee] 将上传：$(Split-Path $setupPath -Leaf), $(Split-Path $zipPath -Leaf), SHA256SUMS.txt"
    if (-not $giteeToken) { Write-PendingBlock 'Gitee（缺少 GITEE_TOKEN）' $giteeCommands }
} elseif (-not $giteeToken) {
    Write-PendingBlock 'Gitee（缺少 GITEE_TOKEN，未发布）' $giteeCommands
} else {
    try {
        Invoke-GiteePublish -Token $giteeToken -Repo $giteeRepo -Tag $tag -Version $Version -NotesPath $notesPath -Files $assets
        Write-Host "[Gitee] 已通过 GITEE_TOKEN 发布：https://gitee.com/$giteeRepo/releases/tag/$tag"
    } catch {
        Write-Warning ("[Gitee] 发布失败：" + (Remove-SecretText $_.Exception.Message $giteeToken))
        Write-PendingBlock 'Gitee 手动待执行步骤' $giteeCommands
    }
}

Write-Host ""
Write-Host "[完成] 发布脚本执行结束（缺少凭据的步骤已列出待执行命令，不阻塞构建）。"
