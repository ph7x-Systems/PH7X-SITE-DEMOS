#!/usr/bin/env bash
# Counter-proof: a test suite that passes proves little until it has been seen to fail.
# This script copies the solution to a temporary directory, checks that the unmutated
# tests pass there, then breaks one business rule at a time in the COPY and requires the
# tests to fail. The working tree is never modified.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

copy="$work/foundations"
mkdir "$copy"
(cd "$here" && tar -cf - --exclude bin --exclude obj .) | (cd "$copy" && tar -xf -)

not_caught=0

build_copy() {
  (cd "$copy" && dotnet build --nologo -warnaserror > "$work/build.log" 2>&1)
}

test_copy() {
  (cd "$copy" && dotnet test --nologo --no-build > "$work/test.log" 2>&1)
}

# mutate <description> <file relative to the solution> <sed expression>
mutate() {
  local description="$1"
  local file="$copy/$2"
  local expression="$3"

  cp "$file" "$work/original"
  sed -e "$expression" "$work/original" > "$file"

  if cmp -s "$work/original" "$file"; then
    echo "NOT CAUGHT: $description (the edit changed nothing)"
    not_caught=1
  elif ! build_copy; then
    echo "NOT CAUGHT: $description (the mutant does not compile)"
    not_caught=1
  elif test_copy; then
    echo "NOT CAUGHT: $description"
    not_caught=1
  else
    echo "caught: $description"
  fi

  cp "$work/original" "$file"
}

if build_copy && test_copy; then
  echo "baseline: the unmutated tests pass"
else
  echo "baseline FAILED: the unmutated tests do not pass; nothing was proved"
  tail -n 30 "$work/build.log" "$work/test.log" 2> /dev/null || true
  exit 1
fi

mutate "Gold rate 7% -> 8% (Stage 01 Procedural)" \
  "src/Pricing/Stage01Procedural/ProceduralPricing.cs" \
  's/subtotal \* 0\.07m/subtotal * 0.08m/'

mutate "Gold rate 7% -> 8% (Stage 05 policy, used by stages 05 to 07)" \
  "src/Pricing/Stage05Interfaces/DiscountPolicies.cs" \
  's/order\.Subtotal \* 0\.07m/order.Subtotal * 0.08m/'

mutate "Gold rate 7% -> 8% (Stage 09 domain service, used by stages 09 and 10)" \
  "src/Pricing/Stage09Domain/Rules.cs" \
  's/Percentage\.Of(7)/Percentage.Of(8)/'

mutate "discount cap 20% -> 25% (Stage 03 discount module)" \
  "src/Pricing/Stage03Modules/Modules.cs" \
  's/CapRate = 0\.20m/CapRate = 0.25m/'

mutate "discount cap 20% -> 25% (Stage 09 domain rule)" \
  "src/Pricing/Stage09Domain/Rules.cs" \
  's/Percentage\.Of(20)/Percentage.Of(25)/'

mutate "coupon no longer requires a first order (Stage 02 function)" \
  "src/Pricing/Stage02NamedFunctions/OrderPricing.cs" \
  's/return isFirstOrder ? RoundMoney(subtotal \* 0\.10m) : 0m;/return RoundMoney(subtotal * 0.10m);/'

mutate "coupon no longer requires a first order (Stage 05 policy)" \
  "src/Pricing/Stage05Interfaces/DiscountPolicies.cs" \
  's/ && order\.IsFirstOrder//'

mutate "free shipping threshold 200 -> 250 (Stage 00 Unstructured)" \
  "src/Pricing/Stage00Unstructured/UnstructuredPricing.cs" \
  's/subtotal - discount < 200m/subtotal - discount < 250m/'

mutate "free shipping threshold 200 -> 250 (Stage 07 composition root)" \
  "src/Pricing/Stage07DependencyInjection/PricingService.cs" \
  's/freeFrom: new Money(200m)/freeFrom: new Money(250m)/'

mutate "midpoint rounding away from zero -> to even (Stage 04 Money, used by stages 04 to 07)" \
  "src/Pricing/Stage04Encapsulation/Money.cs" \
  's/MidpointRounding\.AwayFromZero/MidpointRounding.ToEven/'

mutate "midpoint rounding away from zero -> to even (Stage 09 Money)" \
  "src/Pricing/Stage09Domain/ValueObjects.cs" \
  's/MidpointRounding\.AwayFromZero/MidpointRounding.ToEven/'

mutate "CapDiscount takes the larger amount, not the smaller (Stage 08 RefactoredPricing)" \
  "src/Pricing/Stage08Refactoring/RefactoredPricing.cs" \
  's/Math\.Min(discount, RoundMoney/Math.Max(discount, RoundMoney/'

mutate "Shipping compares with > in place of >= (Stage 08 RefactoredPricing)" \
  "src/Pricing/Stage08Refactoring/RefactoredPricing.cs" \
  's/subtotalAfterDiscount >= FreeShippingFrom/subtotalAfterDiscount > FreeShippingFrom/'

if [ "$not_caught" -ne 0 ]; then
  echo "counter-proof FAILED: at least one mutation was not caught"
  exit 1
fi

echo "counter-proof passed: every mutation was caught"
