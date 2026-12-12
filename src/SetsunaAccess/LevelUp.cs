using System.Collections.Generic;
using Setsuna;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// Control Shift E (pressed twice): every party member, reserves too, gains exactly the EXP for one level.
    /// Done the way the game hands out a sparkle point's EXP (ShiningPointManager): add to charaStatus.exp, then
    /// Common.CheckLvUp, which raises the level, updates the stats and fully heals. Kept only once the game is saved.
    /// </summary>
    internal static class LevelUp
    {
        private static float _armedAt = -10f;

        public static void Press()
        {
            var gs = GameManager.NowGameState;
            if (!Application.loadedLevelName.Contains("_") || (gs != GAME_STATE.FIELD && gs != GAME_STATE.WORLD)
                || UiCampManager.IsShowing || EventManager.IsEvent)
            {
                Speech.Say(Strings.LevelUpFieldOnly);
                return;
            }
            if (Time.unscaledTime - _armedAt > 3f)
            {
                _armedAt = Time.unscaledTime;
                Speech.Say(Strings.LevelUpConfirm);
                return;
            }
            _armedAt = -10f;
            var parts = new List<string>();
            foreach (var id in ParameterManager.PartyMember)
            {
                var c = ParameterManager.GetCharacterParameter(id);
                if (c == null) continue;
                // charaStatus is a struct: change it in place, not through a copy.
                if (c.charaStatus.baseStatus.lv < 99)
                {
                    var need = c.charaStatus.baseStatus.needExp - c.charaStatus.exp;
                    if (need > 0) c.charaStatus.exp += need;
                    Common.CheckLvUp(c.CharaId, c.charaStatus.baseStatus.lv, c.charaStatus.exp);
                }
                parts.Add(Strings.LevelOf(TextClean.Clean(c.Name), c.charaStatus.baseStatus.lv));
            }
            Speech.Say(Strings.LevelUpDone(string.Join(", ", parts.ToArray())));
        }
    }
}
