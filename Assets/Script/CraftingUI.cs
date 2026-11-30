using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CraftingUI : MonoBehaviour
{
    public static CraftingUI Instance { get; private set; }

    [Header("UI References")]
    [SerializeField] private GameObject craftingPanel;
    [SerializeField] private Transform recipeListParent;
    [SerializeField] private GameObject recipeButtonPrefab;
    [SerializeField] private TMP_Text detailTitleText;
    [SerializeField] private TMP_Text detailIngredientsText;
    [SerializeField] private Button craftButton;

    [Header("Recipes")]
    [SerializeField] private List<CraftingRecipe> workbenchRecipes = new List<CraftingRecipe>();

    private CraftingRecipe selectedRecipe;

    private void Awake()
    {
        Instance = this;
        if (craftingPanel != null) craftingPanel.SetActive(false);
        if (craftButton != null) craftButton.onClick.AddListener(OnClickCraft);
    }

    public bool IsOpen => craftingPanel != null && craftingPanel.activeSelf;

    public void Open()
    {
        if (craftingPanel == null) return;
        craftingPanel.SetActive(true);
        BuildRecipeButtons();

        if (workbenchRecipes.Count > 0)
        {
            SelectRecipe(workbenchRecipes[0]);
        }
    }

    public void Close()
    {
        if (craftingPanel != null) craftingPanel.SetActive(false);
    }

    private void BuildRecipeButtons()
    {
        foreach (Transform child in recipeListParent)
        {
            Destroy(child.gameObject);
        }

        foreach (CraftingRecipe recipe in workbenchRecipes)
        {
            if (recipe == null || recipe.resultItem == null) continue;

            GameObject btnObj = Instantiate(recipeButtonPrefab, recipeListParent);
            Image iconImg = btnObj.transform.Find("Icon")?.GetComponent<Image>();
            TMP_Text nameText = btnObj.transform.Find("NameText")?.GetComponent<TMP_Text>();

            if (iconImg != null) iconImg.sprite = recipe.resultItem.icon;
            if (nameText != null) nameText.text = recipe.recipeName;

            CraftingRecipe captured = recipe;
            btnObj.GetComponent<Button>().onClick.AddListener(() => SelectRecipe(captured));
        }
    }

    public void SelectRecipe(CraftingRecipe recipe)
    {
        selectedRecipe = recipe;
        if (selectedRecipe == null) return;

        detailTitleText.text = $"{selectedRecipe.recipeName} (x{selectedRecipe.resultAmount})";

        string ingLines = "";
        foreach (var ing in selectedRecipe.ingredients)
        {
            int owned = InventoryManager.Instance.GetItemCount(ing.item);
            string colorHex = owned >= ing.amount ? "#A8FF9E" : "#FF8A8A";
            ingLines += $"<color={colorHex}>{ing.item.itemName}: {owned} / {ing.amount}</color>\n";
        }

        detailIngredientsText.text = ingLines;
        craftButton.interactable = InventoryManager.Instance.CanCraft(selectedRecipe);
    }

    private void OnClickCraft()
    {
        if (selectedRecipe == null) return;

        if (InventoryManager.Instance.Craft(selectedRecipe))
        {
            SelectRecipe(selectedRecipe); // 제작 후 남은 재료 수량 즉시 갱신
        }
    }
}