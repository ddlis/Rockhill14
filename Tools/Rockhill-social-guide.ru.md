# Rockhill14: как добавить социальное приглашение

Панель «Общение» открывается через контекстное меню своего или другого персонажа. Она отправляет приватное приглашение, а не автоматически выполняет действие. Получатель решает самостоятельно, принять его или нет.

## Пример: добавить поклон

1. В `Content.Shared/Rockhill/RockhillInvitation.cs` добавь значение `Bow` **в конец** перечисления `RockhillScene`. Не переставляй существующие значения: первые три являются сохранёнными битами локальных фильтров.
2. В `RockhillScenePolicy.FilterCategory` отнеси поклон к обычному общению:

   ```csharp
   RockhillScene.Greet or RockhillScene.Wave or RockhillScene.Bow => RockhillScene.Conversation,
   ```

   `IsSupportedScene` распознает новое значение перечисления. Не создавай четвёртый бит для отдельного жеста: формат `RockhillPrivateProfile` поддерживает три категории (разговор, контакт, романтическая сцена).
3. Добавь строку в `Resources/Locale/ru-RU/rockhill/social.ftl`:

   ```ftl
   rockhill-scene-Bow = Поклониться
   rockhill-social-complete-Bow = Вы и { $name } кланяетесь друг другу.
   ```

   И в `Resources/Locale/en-US/rockhill/social.ftl`:

   ```ftl
   rockhill-scene-Bow = Bow
   rockhill-social-complete-Bow = You and { $name } bow to each other.
   ```

4. `Content.Client/Lobby/RockhillInvitationSystem.cs`, метод `Refresh()`, автоматически создаёт кнопки для всех значений `RockhillScene`. Кнопка вызывает `RequestScene(target, scene)`. Не требуется отдельный сетевой пакет или специальный обработчик принятия. Метод `OnAccepted()` показывает обеим сторонам приватный текст `rockhill-social-complete-<Scene>` с именем второго персонажа только после совпадения ID, адресата и вида запроса. Для каждой новой сцены добавляй обе локализации завершения: если перевода нет, клиент использует нейтральное подтверждение согласия, а не выдумывает жест.
5. `Content.Client/Lobby/RockhillPrivateProfile.cs` (`Allows`, `Toggle`) использует категорию через `FilterCategory`; настройка остаётся локальной. `Content.Client/Lobby/UI/HumanoidProfileEditor.RockhillPrivate.cs` показывает три общих фильтра, а не переключатель на каждый жест.

## Обязательные правила

- Добавляй только безопасные, неявные социальные жесты. Не превращай меню выбора в автоматическое действие над другим игроком.
- Сохраняй серверную проверку `EligiblePair` в `Content.Server/Rockhill/RockhillInvitationSystem.cs`: два разных подходящих взрослых персонажа, доступность взаимодействия и расстояние до 1,5 тайла. Проверка выполняется и при отправке, и при принятии.
- `TryInvite` создаёт запрос; `TryAccept` подтверждает его только для настоящего получателя и действующего ID. Сохраняй ограничение отправки 20 секунд и срок запроса 30 секунд.
- По умолчанию все фильтры приглашений выключены. Отказ, игнорирование, истечение запроса и настройки получателя не должны давать отправителю информацию о его приватных предпочтениях. Не отправляй профиль или биты согласия на сервер.
- `AcceptIncoming` повторно проверяет локальный фильтр; `DeclineIncoming`, `CancelOutgoing`, `RevokeAll` должны оставаться доступными. Не принимай запрос автоматически. Согласие действует для конкретного приглашения и не обязывает продолжать взаимодействие.

## Проверка

В `Content.IntegrationTests/Tests/Rockhill/RockhillInvitationTest.cs` дополни тест `ExistingPrivacyBitsStayPrivateAndMapToNewSafeSocialChoices`: поклон требует категории Conversation, без неё запрещён, после её включения разрешён; остальные категории не меняются. В тесте `InvitationsRequireEligibleAdultsAndExplicitAcceptanceWithoutRevealingFilters` добавь сценарий нового жеста (принять/отклонить/отозвать/просрочить), сохрани проверки чужого ID, расстояния, возраста и отсутствия уведомлений о приватных фильтрах.

Из корня репозитория:

```powershell
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj --filter FullyQualifiedName~RockhillInvitationTest
```

Проверяй также вручную двумя тестовыми клиентами: новая кнопка отображается на обоих языках, без принятия ничего не происходит, отказ не выдаёт настройки получателя. Изменение enum и локализации добавляет приглашение и приватное текстовое описание согласованного действия, но не анимацию и не принудительное движение.
