#!/bin/bash

################################################## variables ##################################################
BASE_URL="http://localhost:5102/Auth"
# BASE_URL="https://zu-app-test-notification.azurewebsites.net/Auth"
TMP_DIR="tmp"

################################################## functions ##################################################
# Usage: post <endpoint> <json-data>
post() {
  local name="$1"
  local data="$2"

  local out="${TMP_DIR}/${name}.json"
  local status
  status=$(curl -s -o "$out" -w "%{http_code}" -X POST "${BASE_URL}/${name}" \
    -H "Content-Type: application/json" \
    -d "$data")

  # print the status in the console
  local color="\e[32m"                       # green for 2xx
  [[ "$status" != 2* ]] && color="\e[31m"    # red otherwise
  printf "%-20s ${color}%s\e[0m\n" "$name" "$status"
}

verify_email() {
  post "VerifyEmail" '{
    "Email": "test@example.com",
    "AppUrl": "https://example.com/verify",
    "Token": "sample-token"
  }'
}

verify_phone() {
  post "VerifyPhone" '{
    "Phone": "+15555550123",
    "Token": "sample-token"
  }'
}

two_factor_email() {
  post "SendTwoFactorEmail" '{
    "Email": "test@example.com",
    "Token": "123456"
  }'
}

two_factor_sms() {
  post "SendTwoFactorSms" '{
    "Phone": "+15555550123",
    "Token": "123456"
  }'
}

################################################## execute ##################################################
clear
rm -rf $TMP_DIR
mkdir -p $TMP_DIR
verify_email
verify_phone
two_factor_email
two_factor_sms
