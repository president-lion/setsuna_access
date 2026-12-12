using Setsuna;
using UnityEngine;

namespace SetsunaAccess
{
    /// <summary>
    /// Battle results (UiResultWindow). Its state machine waits for Confirm at ExpEnd and
    /// ShowGetItem; each panel is read once when the state reaches it. Game over too.
    /// </summary>
    internal static class Results
    {
        private static UiResultWindow _win;
        private static int _lastState = -1;
        private static bool _gameOver;

        public static void OnOpen(UiResultWindow win)
        {
            _win = win;
            // The window keeps its state from the last battle until Open resets it a moment later: start from it,
            // so a leftover ChackSublimation isn't read as new.
            _lastState = (int)win.state;
            _gameOver = false;
            PendingHelp = null;
        }

        /// <summary>Prefix of UiResultWindow.PlayGameOver (only when it will really play).</summary>
        public static void OnGameOver(UiResultWindow win)
        {
            if (win.IsGameOver || _gameOver) return;
            _gameOver = true;
            string text = null;
            try { text = TextClean.Clean(UiCommon.GetGameOverText()); } catch { }
            Speech.Say(string.IsNullOrEmpty(text) ? Strings.GameOver : Strings.GameOver + " " + text);
        }

        /// <summary>The Flux screen's help, said after its title (queued before it, the title cut it off).</summary>
        public static string PendingHelp;

        public static void Tick()
        {
            if (_win == null) return;
            if (!_win.gameObject.activeInHierarchy) { _win = null; return; }

            var state = (int)_win.state;
            if (state == _lastState) return;
            _lastState = state;
            switch (_win.state)
            {
                case UiResultWindow.ResultState.ExpEnd:
                {
                    var line = Ui.ReadAll(Reflect.Get<Component>(_win, "expObject")?.transform);
                    var charas = Reflect.Arr(_win, "charaObjects");
                    if (charas != null)
                        foreach (var c in charas)
                        {
                            var comp = c as Component;
                            if (comp != null && comp.gameObject.activeInHierarchy)
                                line += ". " + Ui.ReadAll(comp.transform);
                        }
                    Speech.Say(line);
                    break;
                }
                case UiResultWindow.ResultState.ShowGetItem:
                    Speech.Say(Ui.ReadAll(Reflect.Get<Component>(_win, "itemObject")?.transform));
                    break;
                case UiResultWindow.ResultState.ChackSublimation:
                {
                    var bar = Reflect.Get<GameObject>(_win, "sub_messageBar");
                    if (bar != null) Speech.Say(Ui.ReadAll(bar.transform));
                    if (PendingHelp != null) { Speech.Say(PendingHelp, false); PendingHelp = null; }
                    Focus.QueueNext();
                    break;
                }
            }
        }
    }
}
