[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$visibleBatContent = @'
@echo off
cd /d "%~dp0"

echo ===================================================
echo  Step 1: Installing Dependencies for Current User
echo ===================================================
for /r %%F in (*VCLibs*.appx *VCLibs*.msix *AppRuntime*.appx *AppRuntime*.msix *UI.Xaml*.appx *UI.Xaml*.msix *NET.Native*.appx *NET.Native*.msix) do (
    echo Installing dependency: %%~nxF
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Add-AppxPackage -Path '%%F' -ErrorAction Stop"
    if errorlevel 1 (
        echo Failed to install dependency: %%~nxF
        pause
        exit /b 1
    )
)

echo.
echo ===================================================
echo  Step 2: Installing Apps for Current User
echo ===================================================
for /r %%F in (*.appx *.msix *.appxbundle *.msixbundle) do (
    echo %%~nxF | findstr /i "VCLibs AppRuntime UI.Xaml NET.Native" >nul
    if errorlevel 1 (
        echo Installing app: %%~nxF
        powershell -NoProfile -ExecutionPolicy Bypass -Command "Add-AppxPackage -Path '%%F' -ErrorAction Stop"
        if errorlevel 1 (
            echo Failed to install app: %%~nxF
            pause
            exit /b 1
        )
    )
)

echo.
echo Installation completed for the current user.
pause
'@

$silentBatContent = @'
@echo off
cd /d "%~dp0"

for /r %%F in (*VCLibs*.appx *VCLibs*.msix *AppRuntime*.appx *AppRuntime*.msix *UI.Xaml*.appx *UI.Xaml*.msix *NET.Native*.appx *NET.Native*.msix) do (
    powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command "try { Add-AppxPackage -Path '%%F' -ErrorAction Stop } catch { $_ | Out-File -Append -LiteralPath '%~dp0install_errors.log'; exit 1 }" >nul 2>&1
    if errorlevel 1 exit /b 1
)

for /r %%F in (*.appx *.msix *.appxbundle *.msixbundle) do (
    echo %%~nxF | findstr /i "VCLibs AppRuntime UI.Xaml NET.Native" >nul
    if errorlevel 1 (
        powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command "try { Add-AppxPackage -Path '%%F' -ErrorAction Stop } catch { $_ | Out-File -Append -LiteralPath '%~dp0install_errors.log'; exit 1 }" >nul 2>&1
        if errorlevel 1 exit /b 1
    )
)

exit /b 0
'@

$currentOutDir = $null
$chFill = [char]35
$chEmpty = [char]45
$cr = [char]13
$ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
$storePriceCache = @{}

function Get-StorePriceInfo($productId) {
    if ($storePriceCache.ContainsKey($productId)) {
        return $storePriceCache[$productId]
    }

    $encodedProductId = [Uri]::EscapeDataString($productId)
    $catalogUrl = "https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds=$encodedProductId&market=US&languages=en-us"
    $catalog = Invoke-RestMethod -Uri $catalogUrl -Headers @{ "User-Agent" = $ua } -TimeoutSec 15
    $product = $catalog.Products | Where-Object { $_.ProductId -eq $productId } | Select-Object -First 1
    if (-not $product) {
        throw "Microsoft Store did not return pricing for product $productId."
    }

    
$hasPrice = $false
$allPurchasePricesFree = $true

foreach ($sku in @($product.DisplaySkuAvailabilities)) {
    foreach ($availability in @($sku.Availabilities)) {
        if (@($availability.Actions) -notcontains "Purchase") {
            continue
        }

        $price = $availability.OrderManagementData.Price

        if (-not $price) {
            throw "Microsoft Store returned an unknown purchase price for product $productId."
        }

        if ($null -ne $price.ListPrice) {
            $currentPrice = [decimal]$price.ListPrice
        } elseif ($null -ne $price.MSRP) {
            $currentPrice = [decimal]$price.MSRP
        } else {
            throw "Microsoft Store returned no verifiable purchase price for product $productId."
        }

        $hasPrice = $true

        if ($currentPrice -ne 0) {
            $allPurchasePricesFree = $false
        }
    }
}

if (-not $hasPrice) {
    throw "Microsoft Store returned no verifiable purchase price for product $productId."
}

$isFree = $allPurchasePricesFree

    $productTitle = $product.LocalizedProperties |
        ForEach-Object { $_.ProductTitle } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Select-Object -First 1
    $result = [PSCustomObject]@{
        IsFree = $isFree
        ProductTitle = if ($productTitle) { $productTitle.Trim() } else { $productId }
    }
    $storePriceCache[$productId] = $result
    return $result
}

function Get-EligibleStoreApps($apps) {
    $eligible = @()
    foreach ($app in $apps) {
        try {
            $priceInfo = Get-StorePriceInfo $app.ID
            if (-not $priceInfo.IsFree) {
                Write-Host "Excluded $($app.ID): the Store lists this app as paid." -ForegroundColor DarkYellow
                continue
            }

            $eligible += [PSCustomObject]@{
                Name = $priceInfo.ProductTitle
                ID = $app.ID
                Source = $app.Source
            }
        } catch {
            Write-Host "Excluded $($app.ID): Store price could not be verified ($($_.Exception.Message))." -ForegroundColor DarkYellow
        }
    }
    return $eligible
}
function Get-StoreAppEligibility($apps) {
    $checked = @()

    foreach ($app in $apps) {
        try {
            $priceInfo = Get-StorePriceInfo $app.ID

            $status = if ($priceInfo.IsFree) {
                "Free"
            } else {
                "Paid"
            }

            $checked += [PSCustomObject]@{
                Name   = $priceInfo.ProductTitle
                ID     = $app.ID
                Source = $app.Source
                Status = $status
                Reason = ""
            }
        } catch {
            $checked += [PSCustomObject]@{
                Name   = $app.Name
                ID     = $app.ID
                Source = $app.Source
                Status = "Unverified"
                Reason = $_.Exception.Message
            }
        }
    }

    return $checked
}
function Search-WingetStore($q) {
    $found = @()
    try {
        $rawSearch = & winget.exe search "$q" --source msstore --accept-source-agreements 2>&1 | Out-String
        $lines = $rawSearch -split "`r?`n" | Where-Object { $_ -match '\b(9[A-Z0-9]{11}|XP[A-Z0-9]{12})\b' }
        foreach ($line in $lines) {
            if ($line -match '\b(9[A-Z0-9]{11}|XP[A-Z0-9]{12})\b') {
                $id = $matches[1].ToUpper()
                $name = ($line -split $id)[0].Trim() -replace '[^\x20-\x7E]', ''
                if (-not [string]::IsNullOrWhiteSpace($name)) {
                    $found += [PSCustomObject]@{ Name = $name.Trim(); ID = $id; Source = "MSStore" }
                }
            }
        }
    } catch {}
    return $found
}

function Search-GlobalStoreAPI($q) {
    $found = @()
    $encoded = [Uri]::EscapeDataString($q)
    $storeHost = "storeedgefd" + ".dsx.mp.microsoft.com"

    # 1. Microsoft Store v8 Global Search API (US Market)
    try {
        $storeSearchUrl = "https://$storeHost/v8.0/pages/search?market=US&locale=en-US&deviceFamily=Windows.Desktop&query=$encoded"
        $resp = Invoke-RestMethod -Uri $storeSearchUrl -Headers @{ "User-Agent" = $ua; "Accept" = "application/json" } -TimeoutSec 12
        $jsonText = $resp | ConvertTo-Json -Depth 12 -Compress
        $matchesCards = [regex]::Matches($jsonText, '"ProductId"\s*:\s*"(9[A-Z0-9]{11}|XP[A-Z0-9]{12})"[^}]*?"Title"\s*:\s*"([^"]+)"', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if ($matchesCards.Count -eq 0) {
            $matchesCards = [regex]::Matches($jsonText, '"Title"\s*:\s*"([^"]+)"[^}]*?"ProductId"\s*:\s*"(9[A-Z0-9]{11}|XP[A-Z0-9]{12})"', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
            foreach ($m in $matchesCards) {
                $found += [PSCustomObject]@{ Name = $m.Groups[1].Value.Trim(); ID = $m.Groups[2].Value.ToUpper(); Source = "StoreGlobal" }
            }
        } else {
            foreach ($m in $matchesCards) {
                $found += [PSCustomObject]@{ Name = $m.Groups[2].Value.Trim(); ID = $m.Groups[1].Value.ToUpper(); Source = "StoreGlobal" }
            }
        }
    } catch {}

    # 2. Store Manifest Search REST API (Additional Search)
try {
            $manifestUrl = "https://$storeHost/v9.0/manifestSearch"
            $payload = @{
                Query = @{
                    KeyWord   = $q
                    MatchType = "Substring"
                }
            } | ConvertTo-Json -Depth 4

            $apiHeaders = @{
                "User-Agent" = "winget-cli WindowsPackageManager/1.9.25200"
                "Accept"     = "application/json"
                "Version"    = "1.0.0"
            }

            $resp = Invoke-RestMethod -Uri $manifestUrl -Method Post -Body $payload -ContentType "application/json; charset=utf-8" -Headers $apiHeaders -TimeoutSec 12
            if ($resp.Data) {
                foreach ($item in $resp.Data) {
                    $id = $item.PackageIdentifier
                    $name = $item.PackageName
                    if ($id -match '^(9[A-Z0-9]{11}|XP[A-Z0-9]{12})$' -and $name) {
                        $found += [PSCustomObject]@{ Name = $name.Trim(); ID = $id.ToUpper(); Source = "ManifestAPI" }
                    }
                }
            }
        } catch {}

    return $found
}

while ($true) {
    Clear-Host
Write-Host "===================================================" -ForegroundColor Cyan
Write-Host "      WinStoreKit V1.1 - Offline Store Builder" -ForegroundColor Cyan
Write-Host "                 Made by Thorenzz" -ForegroundColor DarkCyan
Write-Host "===================================================" -ForegroundColor Cyan
    Write-Host "Only free Store apps, including free apps with in-app purchases, can be searched and downloaded." -ForegroundColor Yellow
    if ($currentOutDir) {
        Write-Host " Active Folder: $currentOutDir" -ForegroundColor DarkGray
        Write-Host "---------------------------------------------------" -ForegroundColor DarkGray
    }

    Write-Host "Select Search Source:" -ForegroundColor Cyan
    Write-Host " [1] Microsoft Store (Winget CLI)" -ForegroundColor White
    Write-Host " [2] Global Store REST API (All Regions / No Winget)" -ForegroundColor White
    Write-Host " [3] Both Sources Combined (Default)" -ForegroundColor White
    Write-Host " [0] Exit" -ForegroundColor DarkGray
    $srcChoice = Read-Host "Choose source (1, 2, 3, or Enter for 3)"
    if ($srcChoice -eq "0") { break }
    if ([string]::IsNullOrWhiteSpace($srcChoice)) { $srcChoice = "3" }

    Write-Host ""
    $query = Read-Host "Enter Store app name or paste Store URL/ID (Enter to go back)"
    if ([string]::IsNullOrWhiteSpace($query)) { continue }

    $selectedApps = @()

        if ($query -match '\b(9[A-Z0-9]{11}|XP[A-Z0-9]{12})\b') {
        $id = $matches[1].ToUpper()
        $checked = @(Get-StoreAppEligibility @([PSCustomObject]@{
            Name = $id
            ID = $id
            Source = "Product ID"
        }))

        $item = $checked[0]
        $color = switch ($item.Status) {
            "Free"       { "Green" }
            "Paid"       { "Red" }
            "Unverified" { "Yellow" }
            default      { "Gray" }
        }

        Write-Host "Product: $($item.Name) ($($item.ID)) - $($item.Status)" -ForegroundColor $color

        if ($item.Status -eq "Free") {
            $selectedApps = @([PSCustomObject]@{
                Name = $item.Name
                ID = $item.ID
                Source = $item.Source
            })
        } else {
            Write-Host "Blocked: only verified free apps can be downloaded." -ForegroundColor Red
            Start-Sleep -Seconds 2
            continue
        }
    } else {
        $rawResults = @()
        if ($srcChoice -eq "1" -or $srcChoice -eq "3") {
            Write-Host "Searching Microsoft Store (Winget) for '$query'..." -ForegroundColor Yellow
            $rawResults += Search-WingetStore $query
        }
        if ($srcChoice -eq "2" -or $srcChoice -eq "3") {
            Write-Host "Searching Global Store REST API (All Regions) for '$query'..." -ForegroundColor Yellow
            $rawResults += Search-GlobalStoreAPI $query
        }

        $deduped = @()
        $seenIds = @{}
        foreach ($item in $rawResults) {
            if (-not $seenIds.ContainsKey($item.ID)) {
                $seenIds[$item.ID] = $true
                $deduped += $item
            }
        }

        $deduped = @(Get-StoreAppEligibility $deduped)
        if ($deduped.Count -eq 0) {
            Write-Host "No Store search results found matching '$query'." -ForegroundColor Red
            Start-Sleep -Seconds 2
            continue
        }

                $results = @()
        $index = 1
        Write-Host ""

        foreach ($item in $deduped) {
            $results += [PSCustomObject]@{
                Num = $index
                Name = $item.Name
                ID = $item.ID
                Source = $item.Source
                Status = $item.Status
            }

            $color = switch ($item.Status) {
                "Free"       { "Green" }
                "Paid"       { "Red" }
                "Unverified" { "Yellow" }
                default      { "Gray" }
            }

            Write-Host (" [{0}] {1} ({2}) [{3}] - {4}" -f $index, $item.Name, $item.ID, $item.Source, $item.Status) -ForegroundColor $color
            $index++
        }

        Write-Host ""
        $choice = Read-Host "Enter number(s) e.g. '1' or '1,3' or 'all' (0 to search again)"
        if ($choice -eq "0" -or [string]::IsNullOrWhiteSpace($choice)) { continue }

        if ($choice.Trim().ToLower() -eq "all") {
            $selectedApps = @($results | Where-Object { $_.Status -eq "Free" })
        } else {
            $nums = $choice -split '[,\s]+' | Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ } | Select-Object -Unique

            foreach ($n in $nums) {
                $matchItem = $results | Where-Object { $_.Num -eq $n }

                if ($matchItem) {
                    if ($matchItem.Status -eq "Free") {
                        $selectedApps += $matchItem
                    } else {
                        Write-Host "Blocked: $($matchItem.Name) is $($matchItem.Status). Only verified free apps can be downloaded." -ForegroundColor Red
                    }
                }
            }
        }

        if ($selectedApps.Count -eq 0) {
            Write-Host "No verified free apps selected." -ForegroundColor Red
            Start-Sleep -Seconds 2
            continue
        }
    }

    if (-not $currentOutDir) {
        $defaultLabel = if ($selectedApps.Count -eq 1) { $selectedApps[0].Name } else { "MultiApp_Kit" }
        $safeName = $defaultLabel -replace '[\\/:*?"<>|]', ''
        $folderInput = Read-Host "Folder name (Press Enter for default: 'Offline_$($safeName)')"
        if ([string]::IsNullOrWhiteSpace($folderInput)) {
            $folderName = "Offline_$($safeName)"
        } else {
            $folderName = $folderInput -replace '[\\/:*?"<>|]', ''
        }
        $currentOutDir = Join-Path $PSScriptRoot $folderName
    }

    if (-not (Test-Path $currentOutDir)) {
        New-Item -ItemType Directory -Path $currentOutDir | Out-Null
    }

    $rgHost = "store.rg-adguard" + ".net"
    $refUrl = "https://$rgHost/"
    $apiUrl = "https://$rgHost/api/GetFiles"
    $headers = @{
        "User-Agent" = $ua
        "Referer"    = $refUrl
    }

    $allValidFiles = @()

    foreach ($app in $selectedApps) {
	Write-Host ""
Write-Host "Resolving Microsoft CDN links for $($app.Name) ($($app.ID))..." -ForegroundColor Yellow
try {
$body = @{
type = "ProductId"
url  = $app.ID
ring = "Retail"
lang = "en-US"
}
$response = Invoke-RestMethod -Uri $apiUrl -Method Post -Headers $headers -Body $body -ContentType "application/x-www-form-urlencoded"
$linkMatches = [regex]::Matches($response, '<a\s+href="([^"]+)"[^>]*>([^<]+)', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
foreach ($m in $linkMatches) {
$dlUrl = $m.Groups[1].Value -replace ([char]38 + 'amp;'), [char]38
$fileName = $m.Groups[2].Value.Trim()
if ($fileName -match '.(appx|msix|appxbundle|msixbundle)$' -and
$fileName -notmatch 'BlockMap' -and
$fileName -notmatch '(arm|arm64|x86)') {
if ($fileName -match '^([^\x5F]+)\x5F(\d+\.\d+\.\d+\.\d+)\x5F') {
$pkgBase = $matches[1]
$pkgVer  = [version]$matches[2]
} else {
$pkgBase = $fileName
$pkgVer  = [version]"0.0.0.0"
}
$allValidFiles += [PSCustomObject]@{
AppName = $app.Name
AppID   = $app.ID
Base    = $pkgBase
Ver     = $pkgVer
Name    = $fileName
Url     = $dlUrl
}
}
}
} catch {
Write-Host "Failed to resolve $($app.Name): $($_.Exception.Message)" -ForegroundColor Red
}
}
if ($allValidFiles.Count -eq 0) {
Write-Host ""
Write-Host "No downloadable .msix/.appx packages found." -ForegroundColor Red
} else {
$latestFiles = @($allValidFiles | Group-Object Base | ForEach-Object {
$_.Group | Sort-Object Ver -Descending | Select-Object -First 1
} | Sort-Object Name -Unique)
$queue = @()
foreach ($f in $latestFiles) {
$queue += [PSCustomObject]@{
AppName = $f.AppName
AppID   = $f.AppID
Name    = $f.Name
Url     = $f.Url
}
}
$allSuccess = $true
$totalFiles = $queue.Count
$grandDownloadedBytes = [long]0
$manifestEntries = @()
Write-Host ""
Write-Host ("Total Queue: {0} package(s)" -f $totalFiles) -ForegroundColor Magenta
for ($i = 0; $i -lt $totalFiles; $i++) {
$file = $queue[$i]
$destPath = Join-Path $currentOutDir $file.Name
$partPath = "$destPath.part"
$fileNum = $i + 1
Write-Host ""
Write-Host "[$fileNum/$totalFiles] $($file.Name)" -ForegroundColor Cyan
$fileSuccess = $false
for ($attempt = 1; $attempt -le 3; $attempt++) {
$attemptStartBytes = $grandDownloadedBytes
$req = $null
$resp = $null
$netStream = $null
$fileStream = $null
try {
if (Test-Path $partPath) { Remove-Item $partPath -Force }
$req = [System.Net.HttpWebRequest]::Create($file.Url)
$req.Method = "GET"
$req.UserAgent = "Microsoft-Delivery-Optimization/10.0"
$req.Timeout = 30000
$req.ReadWriteTimeout = 30000
$req.AllowAutoRedirect = $true
$resp = $req.GetResponse()
$totalBytes = [long]$resp.ContentLength
if ((Test-Path $destPath) -and $totalBytes -gt 0 -and ((Get-Item $destPath).Length -eq $totalBytes)) {
$resp.Close()
$grandDownloadedBytes += $totalBytes
$skipMB = $totalBytes / 1MB
$gSkipMB = $grandDownloadedBytes / 1MB
$fullBar = New-Object string($chFill, 20)
Write-Host ("  TOTAL: File {0}/{1} ({2:N1} MB) | FILE: [$fullBar] 100.0% ({3:N2} MB) | Cached (Skipped)     " -f $fileNum, $totalFiles, $gSkipMB, $skipMB) -ForegroundColor DarkGreen
$manifestEntries += "[$($file.AppName) | $($file.AppID)] $($file.Name) ($([math]::Round($skipMB, 2)) MB | Cached)"
$fileSuccess = $true
break
}
$netStream = $resp.GetResponseStream()
$fileStream = [System.IO.File]::Create($partPath)
$buffer = New-Object byte[] 81920
$totalRead = [long]0
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$lastTickMs = [long]0
$lastTickBytes = [long]0
$speedStr = "0 KB/s"
while (($bytesRead = $netStream.Read($buffer, 0, $buffer.Length)) -gt 0) {
$fileStream.Write($buffer, 0, $bytesRead)
$totalRead += $bytesRead
$grandDownloadedBytes += $bytesRead
$elapsedMs = $sw.ElapsedMilliseconds
if (($elapsedMs - $lastTickMs) -ge 150) {
$deltaSec = ($elapsedMs - $lastTickMs) / 1000.0
$speedKBs = (($totalRead - $lastTickBytes) / 1024.0) / $deltaSec
if ($speedKBs -ge 1024) {
$speedStr = "{0:N2} MB/s" -f ($speedKBs / 1024.0)
} else {
$speedStr = "{0:N0} KB/s" -f $speedKBs
}
$lastTickMs = $elapsedMs
$lastTickBytes = $totalRead
$gDlMB = $grandDownloadedBytes / 1MB
$gPctText = "File $fileNum/$totalFiles ({0:N1} MB)" -f $gDlMB
$dlMB = $totalRead / 1MB
if ($totalBytes -gt 0) {
$pct = [math]::Min(100, ($totalRead * 100.0 / $totalBytes))
$totMB = $totalBytes / 1MB
$filled = [int][math]::Floor($pct / 5)
$bar = (New-Object string($chFill, $filled)) + (New-Object string($chEmpty, (20 - $filled)))
$status = "$cr  TOTAL: $gPctText | FILE: [$bar] {0,5:N1}% ({1:N1}/{2:N1} MB) | {3,-22}" -f $pct, $dlMB, $totMB, $speedStr
} else {
$status = "$cr  TOTAL: $gPctText | FILE: {0:N1} MB | {1,-22}" -f $dlMB, $speedStr
}
Write-Host -NoNewline $status -ForegroundColor Yellow
}
}
$sw.Stop()
$fileStream.Close()
$netStream.Close()
$resp.Close()
if (Test-Path $destPath) { Remove-Item $destPath -Force }
Move-Item -Path $partPath -Destination $destPath -Force
$elapsedSec = [math]::Max(0.01, $sw.Elapsed.TotalSeconds)
$avgKBs = ($totalRead / 1024.0) / $elapsedSec
$avgStr = if ($avgKBs -ge 1024) { "Avg: {0:N2} MB/s" -f ($avgKBs / 1024.0) } else { "Avg: {0:N0} KB/s" -f $avgKBs }
$finalMB = $totalRead / 1MB
$gFinalMB = $grandDownloadedBytes / 1MB
$fullBar = New-Object string($chFill, 20)
$doneMsg = "$cr  TOTAL: File {0}/{1} ({2:N1} MB) | FILE: [$fullBar] 100.0% ({3:N2} MB) | {4,-22}" -f $fileNum, $totalFiles, $gFinalMB, $finalMB, $avgStr
Write-Host $doneMsg -ForegroundColor Green
$manifestEntries += "[$($file.AppName) | $($file.AppID)] $($file.Name) ($([math]::Round($finalMB, 2)) MB | $avgStr)"
$fileSuccess = $true
break
} catch {
if ($fileStream) { try { $fileStream.Close() } catch {} }
if ($netStream) { try { $netStream.Close() } catch {} }
if ($resp) { try { $resp.Close() } catch {} }
if (Test-Path $partPath) { Remove-Item $partPath -Force }
$grandDownloadedBytes = $attemptStartBytes
if ($attempt -lt 3) {
Write-Host ""
Write-Host "  Retry $attempt/2 for $($file.Name)..." -ForegroundColor DarkYellow
Start-Sleep -Seconds 2
} else {
Write-Host ""
Write-Host "  ERROR: Failed to download $($file.Name): $($_.Exception.Message)" -ForegroundColor Red
}
}
}
if (-not $fileSuccess) { $allSuccess = $false }
}
if ($manifestEntries.Count -gt 0) {
$manifestPath = Join-Path $currentOutDir "packages_included.txt"
if (-not (Test-Path $manifestPath)) {
Set-Content -Path $manifestPath -Value "Generated by WinStoreKit v1.1 (Made by Thorenzz)" -Encoding UTF8
}
$headerStamp = "=== Added $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ==="
Add-Content -Path $manifestPath -Value $headerStamp -Encoding UTF8
Add-Content -Path $manifestPath -Value $manifestEntries -Encoding UTF8
Add-Content -Path $manifestPath -Value "" -Encoding UTF8
}
if ($allSuccess) {
            $visBatPath = Join-Path $currentOutDir "install.bat"
            $silBatPath = Join-Path $currentOutDir "install_silent.bat"
            Set-Content -Path $visBatPath -Value $visibleBatContent -Encoding ASCII
            Set-Content -Path $silBatPath -Value $silentBatContent -Encoding ASCII
            Write-Host ""
            Write-Host "Success! Saved packages, install.bat, install_silent.bat & manifest to: $currentOutDir" -ForegroundColor Green

            Write-Host ""
            Write-Host "Would you like to install the downloaded package(s) for the current Windows user?" -ForegroundColor Cyan
            Write-Host " [1] Yes - Install now (Visible progress)" -ForegroundColor White
            Write-Host " [2] Yes - Install silently in background" -ForegroundColor White
            Write-Host " [3] No  - Keep as offline installer kit only (Default)" -ForegroundColor DarkGray
            $installChoice = Read-Host "Choose (1, 2, or Enter to skip)"

            if ($installChoice -eq "1" -or $installChoice -eq "2") {
                $targetBat = if ($installChoice -eq "1") { $visBatPath } else { $silBatPath }

                if ($installChoice -eq "1") {
                    Write-Host "Launching current-user installer..." -ForegroundColor Yellow
                    & cmd.exe /c "`"$targetBat`""
                    if ($LASTEXITCODE -ne 0) {
                        Write-Host "Current-user installation failed with exit code $LASTEXITCODE." -ForegroundColor Red
                    }
                } else {
                    Write-Host "Running silent installation in background..." -ForegroundColor Yellow
                    $installProcess = Start-Process -FilePath "cmd.exe" -ArgumentList "/c `"$targetBat`"" -WindowStyle Hidden -Wait -PassThru
                    if ($installProcess.ExitCode -eq 0) {
                        Write-Host "Installation completed for the current user." -ForegroundColor Green
                    } else {
                        Write-Host "Current-user installation failed with exit code $($installProcess.ExitCode)." -ForegroundColor Red
                    }
                }
            }
        }
}
Write-Host ""
Write-Host "What would you like to do next?" -ForegroundColor Cyan
Write-Host " [1] Add another app into the SAME folder" -ForegroundColor White
Write-Host " [2] Download another app into a NEW folder" -ForegroundColor White
Write-Host " [3] Exit" -ForegroundColor White
$nextAction = Read-Host "Choose (1, 2, or 3)"
if ($nextAction -eq "1") {
continue
} elseif ($nextAction -eq "2") {
$currentOutDir = $null
continue
} else {
break
}
}