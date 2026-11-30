using UnityEngine;

public class Workbench : MonoBehaviour
{
    [SerializeField] private float interactRange = 2.2f;
    [SerializeField] private GameObject interactPrompt; // 머리 위 "[E] 제작" 안내 오브젝트 (선택)

    private Transform player;

    private void Start()
    {
        GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
        if (playerObj != null) player = playerObj.transform;
        if (interactPrompt != null) interactPrompt.SetActive(false);
    }

    private void Update()
    {
        if (player == null || CraftingUI.Instance == null) return;

        float dist = Vector2.Distance(transform.position, player.position);
        bool inRange = dist <= interactRange;

        if (interactPrompt != null)
        {
            interactPrompt.SetActive(inRange && !CraftingUI.Instance.IsOpen);
        }

        if (inRange && Input.GetKeyDown(KeyCode.E))
        {
            if (CraftingUI.Instance.IsOpen) CraftingUI.Instance.Close();
            else CraftingUI.Instance.Open();
        }
        else if (!inRange && CraftingUI.Instance.IsOpen)
        {
            CraftingUI.Instance.Close();
        }
    }
}