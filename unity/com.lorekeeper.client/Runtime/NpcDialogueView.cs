using System;
using System.Linq;
using Lorekeeper.Core.Dialogue;
using Lorekeeper.Core.Llm;
using UnityEngine;
using UnityEngine.UI;

namespace Lorekeeper.Client
{
    /// <summary>
    /// uGUI view for one NPC conversation: sends the player's line to the NPC's agent and shows the answer and
    /// any game actions it took. Input is disabled while a turn runs, because an agent answers one line at a time.
    /// </summary>
    public sealed class NpcDialogueView : MonoBehaviour
    {
        [SerializeField] private LorekeeperClient client;
        [SerializeField] private string npcId = "maren";

        [Header("UI")]
        [SerializeField] private Text npcName;
        [SerializeField] private Text npcLine;
        [SerializeField] private Text status;
        [SerializeField] private InputField playerInput;
        [SerializeField] private Button sendButton;

        private NpcAgent _agent;

        private void Start()
        {
            _agent = client.CreateAgent(npcId);
            npcName.text = _agent.Persona.Name;
            npcLine.text = string.Empty;
            status.text = string.Empty;
            sendButton.onClick.AddListener(Send);
            playerInput.onSubmit.AddListener(_ => Send());
        }

        private void OnDestroy()
        {
            sendButton.onClick.RemoveListener(Send);
            playerInput.onSubmit.RemoveAllListeners();
        }

        // async void is the UI event boundary: every expected failure is handled here, the rest reaches the console.
        private async void Send()
        {
            var line = playerInput.text;
            if (string.IsNullOrWhiteSpace(line) || !sendButton.interactable)
            {
                return;
            }

            SetBusy(true);
            try
            {
                var turn = await _agent.RespondAsync(line, destroyCancellationToken);
                npcLine.text = turn.NpcText;
                status.text = Describe(turn);
                playerInput.text = string.Empty;
            }
            catch (OperationCanceledException)
            {
                return; // the view was destroyed mid-turn
            }
            catch (BudgetExceededException)
            {
                npcLine.text = _agent.Persona.FallbackLine;
                status.text = "This session has used its dialogue budget.";
            }
            catch (LlmException ex)
            {
                npcLine.text = _agent.Persona.FallbackLine;
                status.text = ex.Message;
            }

            SetBusy(false);
        }

        private void SetBusy(bool busy)
        {
            sendButton.interactable = !busy;
            playerInput.interactable = !busy;
            if (busy)
            {
                status.text = _agent.Persona.Name + " is thinking…";
            }
            else
            {
                playerInput.ActivateInputField();
            }
        }

        private static string Describe(DialogueTurn turn)
        {
            if (turn.ToolCalls.Count == 0)
            {
                return string.Empty;
            }

            return string.Join("\n", turn.ToolCalls.Select(c => (c.Outcome.IsError ? "✗ " : "✓ ") + c.Outcome.Content));
        }
    }
}
