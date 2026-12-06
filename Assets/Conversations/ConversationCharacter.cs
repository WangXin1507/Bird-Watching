using TMPro;
using UnityEditor.Search;
using UnityEngine;
using UnityEngine.UI;

namespace BirdWatching.Conversation
{
    [RequireComponent(typeof(UIElement))]
    public class ConversationCharacter : MonoBehaviour
    {
        [SerializeField] Image image;
        [SerializeField] TextMeshProUGUI text;
        [SerializeField] private Image textBox;
        [SerializeField] private Image nameplate;
        [SerializeField] private TextMeshProUGUI nameplateText;
        UIElement element;

        public void SetCharacterSpeech(Sprite portrait, string text, string name, Color color, float duration = 0)
        {
            image.sprite = portrait;
            this.text.text = text;
            this.nameplateText.text = name;
            this.nameplate.color = color;

            element.Show(duration);
        }

        public void HideCharacterSpeech()
        {
            image.sprite = null;
            text.text = "";

            element.Hide();
        }

        public void FadeOutCharacterSpeech()
        {
            image.color = new Color(image.color.r, image.color.g, image.color.b, 0.2f);
            nameplate.color = new Color(nameplate.color.r, nameplate.color.g, nameplate.color.b, 0f);
            nameplateText.color = new Color(nameplateText.color.r, nameplateText.color.g, nameplateText.color.b, 0f);
            text.text = "";
            textBox.color = new Color(textBox.color.r, textBox.color.g, textBox.color.b, 0f);
        }
        
        public void FadeInCharacterSpeech()
        {
            image.color = new Color(image.color.r, image.color.g, image.color.b, 1f);
            nameplate.color = new Color(nameplate.color.r, nameplate.color.g, nameplate.color.b, 1f);
            nameplateText.color = new Color(nameplateText.color.r, nameplateText.color.g, nameplateText.color.b, 1f);
            textBox.color = new Color(textBox.color.r, textBox.color.g, textBox.color.b, 1f);
        }

        void Awake()
        {
            element = GetComponent<UIElement>();
        }
    }
}