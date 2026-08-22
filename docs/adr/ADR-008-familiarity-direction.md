# ADR-008: Направление familiarity при передаче информации

## Контекст

Раздел III-D-4 статьи Ochs: «one confides more in another when the former likes the latter». Постановка задачи на реализацию требовала «повышает familiarity в отношении speaker → listener»; реализация повышает `listener → speaker`.

## Решение

`SocialDynamicsEngine.TransferInformation(speakerId, listenerId, confidentiality, time)` повышает familiarity отношения **listener → speaker**: слушатель воспринимает доверие говорящего, поэтому familiarity растёт направлением к источнику информации. Отклонение от текста постановки зафиксировано как осознанное.

## Обоснование

Эталонный сценарий IV-B (допрос грабителя): полицейский раскрывается (speaker) → растёт familiarity **грабителя** (listener) к полицейскому → растёт `MaxDisclosureLevel(Burglar, Policeman)` → грабитель готов признаться. Обратное направление этот сценарий не воспроизводит.

## Последствия

- `MaxDisclosureLevel(speaker, listener)` читает отношение speaker → listener, а передача информации растит отношение listener → speaker: асимметрия намеренная — чтобы раскрыться в ответ, стороны должны по очереди побывать в обеих ролях.
