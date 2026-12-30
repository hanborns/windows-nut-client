#!/usr/bin/env bash
# Uploads a file to VirusTotal, waits for the result and writes "summary" to the outputs of the step.
# Needs VT_API_KEY. The public API allows 4 requests per minute.
set -euo pipefail
file=$1
api=https://www.virustotal.com/api/v3
sha=$(sha256sum "$file" | cut -d' ' -f1)
link=https://www.virustotal.com/gui/file/$sha

vt() { curl --silent --show-error --fail-with-body --retry 3 --retry-delay 30 --max-time 900 -H "x-apikey: $VT_API_KEY" "$@"; }

# Files over 32 MB need their own upload address.
url=$(vt "$api/files/upload_url" | jq -er .data)
id=$(vt --form "file=@$file" "$url" | jq -er .data.id)
echo "Uploaded, waiting for the scanners: $link"

for _ in $(seq 40); do
  sleep 30
  result=$(vt "$api/analyses/$id")
  if [[ $(jq -r .data.attributes.status <<< "$result") == completed ]]; then
    jq -r '.data.attributes.results | to_entries[] | select(.value.category == "malicious" or .value.category == "suspicious") | "\(.key): \(.value.result)"' <<< "$result"
    summary=$(jq -r --arg link "$link" '.data.attributes.stats | (.malicious + .suspicious) as $bad
      | "[VirusTotal](\($link)): \($bad) of \($bad + .undetected + .harmless) scanners reported something."' <<< "$result")
    echo "$summary" | tee -a "$GITHUB_STEP_SUMMARY"
    echo "summary=$summary" >> "$GITHUB_OUTPUT"
    exit 0
  fi
done
echo "summary=[VirusTotal]($link): the scan was still running." >> "$GITHUB_OUTPUT"
echo "::warning::VirusTotal did not finish in time"
