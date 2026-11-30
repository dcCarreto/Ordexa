# Prints the next release version from the latest one and the merged pull request's release label.
#   hotfix       -> X.Y.Z+1
#   update       -> X.Y+1.0
#   major update -> X+1.0.0
# With no earlier release, the first version is always 0.0.1.
param(
    [string]$Latest, # e.g. 1.2.3, or empty when there is no release yet
    [Parameter(Mandatory)][string]$Bump
)
$ErrorActionPreference = 'Stop'
if (-not $Latest) { return '0.0.1' }
$v = [version]$Latest
switch ($Bump) {
    'hotfix'       { "$($v.Major).$($v.Minor).$($v.Build + 1)" }
    'update'       { "$($v.Major).$($v.Minor + 1).0" }
    'major update' { "$($v.Major + 1).0.0" }
    default        { throw "Unknown release label '$Bump'." }
}
