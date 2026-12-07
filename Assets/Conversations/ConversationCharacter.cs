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
        [SerializeField] private Image shadedImage;
        [SerializeField] TextMeshProUGUI text;
        [SerializeField] private Image textBox;
        [SerializeField] private Image nameplate;
        [SerializeField] private TextMeshProUGUI nameplateText;

        [Header("FadingSettings")] 
        [SerializeField] private float sizeShorten = 0.8f;
        [SerializeField] private float darkenAmount = 0.75f;
        [SerializeField] private float textboxAlpha = 0.8f;
        [SerializeField] private float nameplateAlpha = 0.8f;
        
        UIElement element;

        private Vector3 localScalePrev;
        private Vector2 anchoredPrev;

        public void Start()
        {
            localScalePrev = image.rectTransform.localScale;
            anchoredPrev = image.rectTransform.anchoredPosition;
        }
        
        public void SetCharacterSpeech(Sprite portrait, string text, string name, Color color, float duration = 0)
        {
            image.sprite = portrait;
            shadedImage.sprite = portrait;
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
            //image.color = new Color(image.color.r, image.color.g, image.color.b, 0.2f);
            image.rectTransform.localScale = new Vector3(localScalePrev.x * sizeShorten, localScalePrev.y * sizeShorten, localScalePrev.z * sizeShorten);
            image.rectTransform.anchoredPosition = new Vector2(anchoredPrev.x, anchoredPrev.y - image.rectTransform.rect.height * ((1 - sizeShorten)/2f * localScalePrev.y));
            shadedImage.rectTransform.localScale = image.rectTransform.localScale;
            shadedImage.rectTransform.anchoredPosition = image.rectTransform.anchoredPosition; 

            
            shadedImage.color = new Color(shadedImage.color.r, shadedImage.color.g, shadedImage.color.b, darkenAmount);
            //nameplate.color = new Color(nameplate.color.r, nameplate.color.g, nameplate.color.b, 0f);
            //nameplateText.color = new Color(nameplateText.color.r, nameplateText.color.g, nameplateText.color.b, 0f);
            nameplate.gameObject.SetActive(false);
            //text.text = "";
            //textBox.color = new Color(textBox.color.r, textBox.color.g, textBox.color.b, 0f);
            textBox.gameObject.SetActive(false);
        }
        
        public void FadeInCharacterSpeech()
        {
            //image.color = new Color(image.color.r, image.color.g, image.color.b, 1f);
            
            //height/2 * scaley - height/2 * newscaley
            
            image.rectTransform.localScale = localScalePrev;
            image.rectTransform.anchoredPosition = anchoredPrev;
            shadedImage.rectTransform.localScale = image.rectTransform.localScale;
            shadedImage.rectTransform.anchoredPosition = image.rectTransform.anchoredPosition; 
            
            shadedImage.color = new Color(shadedImage.color.r, shadedImage.color.g, shadedImage.color.b, 0f);
            //nameplate.color = new Color(nameplate.color.r, nameplate.color.g, nameplate.color.b, 1f);
            //nameplateText.color = new Color(nameplateText.color.r, nameplateText.color.g, nameplateText.color.b, 1f);
            nameplate.gameObject.SetActive(true);
            //textBox.color = new Color(textBox.color.r, textBox.color.g, textBox.color.b, textboxAlpha);
            textBox.gameObject.SetActive(true);
        }

        void Awake()
        {
            element = GetComponent<UIElement>();
        }
    }
}