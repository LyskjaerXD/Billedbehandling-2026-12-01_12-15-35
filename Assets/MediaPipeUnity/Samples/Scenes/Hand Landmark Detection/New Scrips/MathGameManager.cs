using System.Collections;
using UnityEngine;
using TMPro;

public class MathGameManager : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI questionText;
    [SerializeField] private TextMeshProUGUI feedbackText;

    private int correctAnswer;
    private bool waitingForNextQuestion = false;

    void Start()
    {
        GenerateQuestion();
        feedbackText.text = "Vis dit svar!";
    }

    public void CheckAnswer(int fingerCount)
    {
        if (waitingForNextQuestion)
            return;

        if (fingerCount == correctAnswer)
        {
            waitingForNextQuestion = true;
            feedbackText.text = "Korrekt!";

            StartCoroutine(NextQuestionAfterDelay());
        }
    }

    private IEnumerator NextQuestionAfterDelay()
    {
        // Vent 3 sekunder før næste spørgsmål
        yield return new WaitForSeconds(1f);

        GenerateQuestion();

        feedbackText.text = "Vis dit svar!";
        waitingForNextQuestion = false;
    }

    private void GenerateQuestion()
    {
        bool isAddition = Random.Range(0, 2) == 0;

        int number1 = Random.Range(0, 6);
        int number2;

        if (isAddition)
        {
            number2 = Random.Range(0, 6 - number1);

            correctAnswer = number1 + number2;

            questionText.text = number1 + " + " + number2 + " = ?";
        }
        else
        {
            number2 = Random.Range(0, number1 + 1);

            correctAnswer = number1 - number2;

            questionText.text = number1 + " - " + number2 + " = ?";
        }
    }
}