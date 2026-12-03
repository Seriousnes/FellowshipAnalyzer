# Deploys the certificate and fellowshipanalyzer stacks, then writes the values the deploy workflow reads into the
# repository's GitHub Actions variables and secrets. Run it again after a template change; it keeps the API server's
# access key the repository already holds.
#
#     pwsh deploy/aws/provision.ps1
param(
  [string]$Repository = 'Seriousnes/FellowshipAnalyzer'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$StackName = 'fellowshipanalyzer'
$CertificateStackName = 'fellowshipanalyzer-certificate'
$Region = 'ap-southeast-2'
$CertificateRegion = 'us-east-1'
$InstanceName = 'seriousnes'
$Domain = 'fellowshipanalyzer.com'
$SiteRecordName = 'www.fellowshipanalyzer.com'
$ApiRecordName = 'api.fellowshipanalyzer.com'

$ScriptRoot = Split-Path -Parent $PSCommandPath
$TemplatePath = Join-Path $ScriptRoot 'fellowshipanalyzer.yaml'
$CertificateTemplatePath = Join-Path $ScriptRoot 'fellowshipanalyzer-certificate.yaml'

$zones = aws route53 list-hosted-zones-by-name --dns-name $Domain --max-items 10 --output json | ConvertFrom-Json
$zone = $zones.HostedZones | Where-Object { $_.Name -eq "$Domain." } | Select-Object -First 1
if (-not $zone) { throw "No Route 53 hosted zone matches $Domain." }
$HostedZoneId = $zone.Id -replace '^/hostedzone/', ''

$instance = (aws lightsail get-instance --instance-name $InstanceName --region $Region --output json | ConvertFrom-Json).instance
$Ipv4 = $instance.publicIpAddress
$Ipv6 = $instance.ipv6Addresses | Select-Object -First 1
if (-not $Ipv4) { throw "Lightsail instance $InstanceName has no public IPv4 address." }
if (-not $Ipv6) { throw "Lightsail instance $InstanceName has no IPv6 address." }

$OidcProviderArn = @(aws iam list-open-id-connect-providers --query 'OpenIDConnectProviderList[].Arn' --output json | ConvertFrom-Json) |
  Where-Object { $_ -like '*/token.actions.githubusercontent.com' } | Select-Object -First 1
$ownsProvider = $null
try {
  $ownsProvider = (aws cloudformation describe-stack-resources --stack-name $StackName --region $Region `
      --query "StackResources[?LogicalResourceId=='GitHubOidcProvider'].PhysicalResourceId" --output text 2>$null)
}
catch { }
if ($ownsProvider -and $ownsProvider.Trim() -and $ownsProvider.Trim() -ne 'None') { $OidcProviderArn = '' }
if (-not $OidcProviderArn) { $OidcProviderArn = '' }

aws cloudformation validate-template --template-body "file://$CertificateTemplatePath" --region $CertificateRegion | Out-Null
aws cloudformation validate-template --template-body "file://$TemplatePath" --region $Region | Out-Null

Write-Host "Deploying $CertificateStackName in $CertificateRegion. ACM validates $SiteRecordName and $Domain through DNS, which takes a few minutes on the first run."

aws cloudformation deploy `
  --template-file $CertificateTemplatePath `
  --stack-name $CertificateStackName `
  --region $CertificateRegion `
  --no-fail-on-empty-changeset `
  --parameter-overrides `
    "HostedZoneId=$HostedZoneId" `
    "SiteRecordName=$SiteRecordName" `
    "ApexRecordName=$Domain"

$CertificateArn = (aws cloudformation describe-stacks --stack-name $CertificateStackName --region $CertificateRegion --query "Stacks[0].Outputs[?OutputKey=='CertificateArn'].OutputValue" --output text).Trim()

aws cloudformation deploy `
  --template-file $TemplatePath `
  --stack-name $StackName `
  --region $Region `
  --capabilities CAPABILITY_NAMED_IAM `
  --no-fail-on-empty-changeset `
  --parameter-overrides `
    "HostedZoneId=$HostedZoneId" `
    "SiteRecordName=$SiteRecordName" `
    "ApexRecordName=$Domain" `
    "ApiRecordName=$ApiRecordName" `
    "CertificateArn=$CertificateArn" `
    "Ipv4=$Ipv4" `
    "Ipv6=$Ipv6" `
    "GitHubRepository=$Repository" `
    "GitHubOidcProviderArn=$OidcProviderArn"

$outputList = @(aws cloudformation describe-stacks --stack-name $StackName --region $Region --query 'Stacks[0].Outputs' --output json | ConvertFrom-Json)
$outputs = @{}
foreach ($o in $outputList) { $outputs[$o.OutputKey] = $o.OutputValue }

gh variable set AWS_REGION --repo $Repository --body $Region
gh variable set AWS_PUBLISH_ROLE_ARN --repo $Repository --body $outputs['PublishRoleArn']
gh variable set SITE_BUCKET --repo $Repository --body $outputs['SiteBucketName']
gh variable set CACHE_BUCKET --repo $Repository --body $outputs['CacheBucketName']
gh variable set DISTRIBUTION_ID --repo $Repository --body $outputs['DistributionId']

$ServerUser = $outputs['ServerUserName']
$serverKeys = @(aws iam list-access-keys --user-name $ServerUser --query 'AccessKeyMetadata[].AccessKeyId' --output json | ConvertFrom-Json)
$heldSecrets = @(gh secret list --repo $Repository --json name --jq '.[].name')
if ($serverKeys.Count -eq 0 -or $heldSecrets -notcontains 'API_SERVER_AWS_SECRET_ACCESS_KEY') {
  foreach ($old in $serverKeys) { aws iam delete-access-key --user-name $ServerUser --access-key-id $old }
  $serverKey = (aws iam create-access-key --user-name $ServerUser --output json | ConvertFrom-Json).AccessKey
  gh secret set API_SERVER_AWS_ACCESS_KEY_ID --repo $Repository --body $serverKey.AccessKeyId
  gh secret set API_SERVER_AWS_SECRET_ACCESS_KEY --repo $Repository --body $serverKey.SecretAccessKey
  Write-Host "Wrote a new access key for $ServerUser into the repository's secrets."
}
else {
  Write-Host "The repository already holds the access key of $ServerUser."
}

Write-Host ""
Write-Host "Stack:        $StackName"
Write-Host "Certificate:  $CertificateStackName ($CertificateRegion)"
Write-Host "Site bucket:  $($outputs['SiteBucketName'])"
Write-Host "Cache bucket: $($outputs['CacheBucketName'])"
Write-Host "Distribution: https://$($outputs['DistributionDomainName']) ($($outputs['DistributionId']))"
Write-Host "API origin:   https://$ApiRecordName"
Write-Host "Publish role: $($outputs['PublishRoleArn'])"
Write-Host ""
Write-Host "Cutover: alias the $SiteRecordName and $Domain A and AAAA records to $($outputs['DistributionDomainName'])."
