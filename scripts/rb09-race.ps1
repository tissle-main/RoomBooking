<#
.SYNOPSIS
    RB-09: sends N booking requests for one room and one period at the same moment, from N new users, and counts the answers.

.DESCRIPTION
    Run it against a running application (the AppHost, database appdb). Each request comes from its own user; requests are
    spread over the given base URLs in turn, so with two URLs half go to each Web API instance. The users are registered and
    logged in first, then all booking requests are started together.

    Expected result: one 200 and N-1 409 (Booking.Overlaps). Check the database independently with
    docs/concurrency/rb09-verify.sql.

    A second Web API instance starts when the AppHost runs with WebApi:SecondInstance = true:
        $env:WebApi__SecondInstance = 'true'; dotnet run --project .\RoomBooking.AppHost
    It (roombooking-webapi-2) listens on https://localhost:7129 next to the first one on 7128. Use the https URLs: in Development an http request is
    redirected to https, and the redirect drops the Authorization header, so every booking request would get 401.

.EXAMPLE
    .\scripts\rb09-race.ps1
.EXAMPLE
    .\scripts\rb09-race.ps1 -BaseUrls https://localhost:7128, https://localhost:7129
.EXAMPLE
    .\scripts\rb09-race.ps1 -RoomId 0193... -Start 2031-03-02T10:00:00Z -End 2031-03-02T11:00:00Z
#>
param(
    [string[]] $BaseUrls = @('https://localhost:7128'),
    [int] $Count = 20,
    [Guid] $RoomId = [Guid]::Empty,
    # A free period by default: a random day far ahead, so repeated runs do not hit each other's bookings.
    [DateTimeOffset] $Start = [DateTimeOffset]::new([DateTime]::UtcNow.Date.AddDays(3650 + (Get-Random -Maximum 20000)).AddHours(10), [TimeSpan]::Zero),
    [DateTimeOffset] $End = [DateTimeOffset]::MinValue
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
if($End -eq [DateTimeOffset]::MinValue) { $End = $Start.AddHours(1) }
$password = 'Passw0rd1'

function New-JsonContent($value) {
    $json = $value | ConvertTo-Json -Compress
    return [System.Net.Http.StringContent]::new($json, [System.Text.Encoding]::UTF8, 'application/json')
}

# 1. Users: one per request, each with its own client on the instance it will book through.
$clients = @()
for($i = 0; $i -lt $Count; $i++) {
    $client = [System.Net.Http.HttpClient]::new()
    $client.BaseAddress = [Uri]$BaseUrls[$i % $BaseUrls.Count]
    $email = "rb09-$([Guid]::NewGuid().ToString('N'))@example.test"
    $credentials = @{ email = $email; password = $password }

    $register = $client.PostAsync('/api/auth/register', (New-JsonContent $credentials)).GetAwaiter().GetResult()
    if(-not $register.IsSuccessStatusCode) { throw "Register failed on $($client.BaseAddress): $([int]$register.StatusCode) $($register.Content.ReadAsStringAsync().Result)" }
    $login = $client.PostAsync('/api/auth/login', (New-JsonContent $credentials)).GetAwaiter().GetResult()
    if(-not $login.IsSuccessStatusCode) { throw "Login failed on $($client.BaseAddress): $([int]$login.StatusCode) $($login.Content.ReadAsStringAsync().Result)" }
    $token = ($login.Content.ReadAsStringAsync().Result | ConvertFrom-Json).accessToken
    $client.DefaultRequestHeaders.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $token)
    $clients += $client
}

# 2. The room: the given one, or the first free (no payment) room.
if($RoomId -eq [Guid]::Empty) {
    $rooms = $clients[0].GetStringAsync('/api/rooms').GetAwaiter().GetResult() | ConvertFrom-Json
    $room = @($rooms | Where-Object { $_.isFree }) | Select-Object -First 1
    if($null -eq $room) { throw 'No free room found; pass -RoomId.' }
    $RoomId = [Guid]$room.id
}

Write-Host "Room $RoomId, $($Start.ToString('u')) - $($End.ToString('u')), $Count requests over: $($BaseUrls -join ', ')"

# 3. The race: every request object is ready before the first one is sent, then all are started in one loop.
$body = @{ title = 'RB-09 race'; roomId = $RoomId; startTime = $Start.ToString('o'); endTime = $End.ToString('o') }
$requests = foreach($client in $clients) {
    $message = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, '/api/bookings/new')
    $message.Content = New-JsonContent $body
    @{ Client = $client; Message = $message }
}
$tasks = foreach($request in $requests) { $request.Client.SendAsync($request.Message) }
[System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks)

# 4. The answers.
$results = for($i = 0; $i -lt $tasks.Count; $i++) {
    $response = $tasks[$i].Result
    [pscustomobject]@{
        Instance = $clients[$i].BaseAddress.ToString()
        Status   = [int]$response.StatusCode
        Body     = $response.Content.ReadAsStringAsync().Result
    }
}
$results | Group-Object Instance, Status | Sort-Object Name | Format-Table @{ n = 'Instance, status'; e = { $_.Name } }, Count -AutoSize

$ok = @($results | Where-Object Status -eq 200).Count
$conflicts = @($results | Where-Object { $_.Status -eq 409 -and $_.Body -like '*Booking.Overlaps*' }).Count
$others = @($results | Where-Object { $_.Status -ne 200 -and -not ($_.Status -eq 409 -and $_.Body -like '*Booking.Overlaps*') })
Write-Host "200: $ok, 409 Booking.Overlaps: $conflicts, other: $($others.Count)"
foreach($other in $others) { Write-Host "  $($other.Instance) $($other.Status) $($other.Body)" }

foreach($client in $clients) { $client.Dispose() }

if($ok -eq 1 -and $conflicts -eq ($Count - 1)) {
    Write-Host 'PASS: one booking, the rest got 409.' -ForegroundColor Green
    exit 0
}
Write-Host "FAIL: expected 1 x 200 and $($Count - 1) x 409." -ForegroundColor Red
exit 1
