#!/bin/sh
# Fails if Btd6Mcp.Game calls anything on the banned list (research README §5, ADR 0004):
# cheats, bypasses, cost overrides, direct Profile writes and saves. CI runs this; so can you:
#
#   sh mod/tools/check-banned-calls.sh            # checks mod/src/Btd6Mcp.Game
#   sh mod/tools/check-banned-calls.sh <dir>      # checks another directory
#
# Comments are stripped before matching, so documentation may name a banned call.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
dir=${1:-"$here/../src/Btd6Mcp.Game"}

# One extended regex per line. Each names a call or write a player cannot make.
patterns=$(cat <<'PATTERNS'
\bAddCash\b
\bSetCash\b
\bCheatSetCash\b
\bQuickSetCash\b
\bAddHealth\b
\bSetHealth\b
\bSetMaxHealth\b
\bAddMaxHealth\b
\bSetSandboxHealth\b
\bResetHealth\b
\bhealth\.Value\s*=
\bSetRound\b
\bCheatSetRound\b
\bSetEndRound\b
\bSpawnBloons\b
\bTowerManager\b.*\bCreateTower\b
\.CreateTower\(
ignore[A-Za-z]*Checks\s*:\s*true
isInstaTower\s*:\s*true
isEditorTower\s*:\s*true
costOverride\s*:\s*([^-[:space:]]|-[02-9]|-1[0-9])
deductCash\s*:\s*false
nonUpgradeCashInvestment\s*:\s*[^0[:space:]]
\bIsImmediateMode\b
\bActivate\(\s*true\s*\)
\bUpgradeToLevel\b
\bUpgradeHeroToLevel\b
\bAddXp\b
\bAddTowerXP\b
\bGainPlayerXP\b
\binvestmentInfo\b
\bpowerManager\b
\bActivatePower\b
\bActivateInstaTower\b
\bActivateEditorPower\b
\bCheckAndConsumePower\b
\bContinueFromCheckpoint\b
\bExecuteContinueFromCheckpoint\b
\bLoadFromCheckpoint\b
\bSetupBossChallenge\b
\bSetupBossRush\b
\bSetupContestedTerritory\b
\bSetupRogueGame\b
\bSetupFrontierGame\b
\bResetAbilityCooldowns\b
\bApplyAbilityCustomInputData\b
\bSetAbilityCustomInputData\b
\.ApplyCustomInputData\(
\bobjectIdValue\s*=
\bResetCooldown\b
\bMaxCorvusManaAndResetSpells\b
\bMaxGeraldoStock\b
\bAddMana\b
\bSendCash\b
\bCollectFromAllBanks\b
\bSellAllTowers\b
\bDeleteAllTowers\b
\bDestroyAllBloons\b
\bClearBloons\b
\bForceDefeat\b
\bWin\(\)
\.Save\(\)
\bSaveNow\b
\bSavePlayerData\b
\bAddMonkeyMoney\b
\bSetMonkeyMoney\b
\bGainMonkeyMoney\b
\bGainTrophies\b
\bConsumeInstaTower\b
\bConsumePower\b
\bAddPower\b
\bAddInstaTower\b
\bAcquireKnowledge\b
\bAcquireUpgrade\b
\bRemoveUnlockedTower\b
\bUnlockMap\b
\bSetSavedMap\b
\bRemoveSavedMap\b
\bSetHoney\b
\bCheat[A-Za-z]*\(
\b(monkeyMoney|knowledgePoints|KnowledgePoints|acquiredKnowledge|acquiredUpgrades|unlockedTowers|unlockedHeroes|towerXp|xp|powersData|instaTowers|mapInfo|savedMaps)\b\s*(=[^=]|\+=|-=)
\b(monkeyMoney|knowledgePoints|acquiredKnowledge|acquiredUpgrades|unlockedTowers|unlockedHeroes|towerXp|xp|powersData|instaTowers|savedMaps)\b\??\.(Write|Add|Remove|Clear|SetHoney|WriteRemoved)\(
\[[^]]*\]\s*\.\s*(quantity|Quantity)\s*=
PATTERNS
)

files=$(find "$dir" -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*')
[ -n "$files" ] || { echo "check-banned-calls: no .cs files under $dir" >&2; exit 2; }

status=0
for f in $files; do
  # Drop // comments (including ///) and /* */ blocks on one line; keep line numbers.
  stripped=$(sed -e 's#//.*$##' -e 's#/\*.*\*/##g' "$f")
  printf '%s\n' "$patterns" | while IFS= read -r p; do
    [ -n "$p" ] || continue
    printf '%s\n' "$stripped" | grep -nE -- "$p" | while IFS= read -r hit; do
      echo "BANNED $f:${hit%%:*}: /$p/ ->${hit#*:}"
    done
  done

  # Calls whose safe form needs named arguments: every CreateTowerAt, UpgradeTower and
  # UpgradeTowerParagon call (joined across lines) must spell out its Player Path values.
  joined=$(printf '%s\n' "$stripped" | tr '\n' ' ')
  printf '%s\n' "$joined" | grep -oE '\.CreateTowerAt\([^;]*;' | while IFS= read -r call; do
    for need in 'ignoreInventoryChecks: false' 'ignorePlacementChecks: false' 'isInstaTower: false' \
                'isEditorTower: false' 'costOverride: -1' 'deductCash: true'; do
      case "$call" in *"$need"*) ;; *) echo "BANNED $f: CreateTowerAt without '$need' ->$call" ;; esac
    done
  done
  printf '%s\n' "$joined" | grep -oE '\.UpgradeTower(Paragon)?\([^;]*;' | while IFS= read -r call; do
    case "$call" in *'nonUpgradeCashInvestment: 0'*) ;; *) echo "BANNED $f: upgrade without 'nonUpgradeCashInvestment: 0' ->$call" ;; esac
  done
done > "${TMPDIR:-/tmp}/btd6-banned.$$" || true

if [ -s "${TMPDIR:-/tmp}/btd6-banned.$$" ]; then
  cat "${TMPDIR:-/tmp}/btd6-banned.$$"
  status=1
  echo "check-banned-calls: banned calls found (research README §5, ADR 0004)." >&2
else
  echo "check-banned-calls: ok ($(printf '%s\n' "$files" | wc -l | tr -d ' ') files)"
fi
rm -f "${TMPDIR:-/tmp}/btd6-banned.$$"
exit $status
