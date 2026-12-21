# Rockhill 14

**Rockhill 14** — независимый форк [Space Station 14](https://github.com/space-wizards/space-station-14) и попытка воссоздать [Redmoon](https://github.com/BlueMoon-Labs/Redmoon-Keep) на SS14: мрачное средневековое фэнтези вместо космической станции. Мы переносим не только внешний вид, но и то, как игра ощущается: прицельный ближний бой, хват и борьбу, последствия травм и ограниченный обзор.

Проект в активной разработке. Roguetest — рабочая площадка для проверки механик, а не готовый мир: часть предметов и станков пока служит декорацией.

## Локальный запуск из исходников

Понадобятся Git и **.NET SDK 10.0.100 или более свежий SDK из ветки 10.0** (см. [global.json](global.json)). Клонируйте репозиторий через Git, а не скачивайте ZIP: движок RobustToolbox подключён подмодулем.

```powershell
git clone https://github.com/ddlis/Rockhill14.git
cd Rockhill14
git submodule update --init --recursive
```

> Подмодуль берёт закреплённую ревизию из [форка движка Rockhill](https://github.com/ddlis/RobustToolbox/tree/rockhill-engine). Не заменяйте её последней версией из апстрима. Если обновляете старый клон Rockhill, сначала выполните `git submodule sync --recursive`, затем `git submodule update --init --recursive`.

Откройте два терминала в корне проекта. Сначала запустите сервер, затем клиент. Первый запуск также соберёт проект.

| Окно | Windows (PowerShell) | Linux |
| --- | --- | --- |
| Сервер | `./runserver.bat` | `bash runserver.sh` |
| Клиент | `./runclient.bat` | `bash runclient.sh` |

В главном меню клиента выберите прямое подключение и укажите `localhost:1212`. Обычный сервер запускает средневековый профиль Rockhill: в лобби доступен Roguetest, без событий космической станции и шаттлов. Для старой карты Dev используйте отдельно `./runserver-Tools.bat` или `bash runserver-Tools.sh`. Запускайте только один сервер одновременно. Это инструкция для локального теста, не для публичного сервера.

В Visual Studio выберите запускаемый проект `Content.Server` и профиль **Rockhill**. Кнопка запуска по умолчанию использует Roguetest; **Dev (SS14 tools)** оставляет старую площадку. Те же параметры напрямую: `dotnet run --project Content.Server --no-launch-profile -- --cvar config.presets=rockhill-medieval`.

## Как проверить Roguetest

1. В обычном лобби отметьтесь готовым и запустите раунд. Roguetest выбирается автоматически; `forcemap RockhillRogueTest` нужен только при ручном выборе карты в другом профиле.
2. На карте проверьте освещение жаровен и печей. Встаньте рядом с мобом и повернитесь: местность за спиной остаётся под туманом, а моб скрывается.
3. На левой панели переключите **RUN** и **SNEAK**. Удерживать кнопку мыши не нужно; повторный клик возвращает обычный шаг.
4. Для проверки булавы введите `spawn RockhillIronMace`. Возьмите её двумя руками, выберите **SMASH** и нажмите ПКМ: после короткого замаха удар заденет максимум одну цель в секторе. Для сравнения переключитесь на **STRIKE**: ПКМ даёт быстрый взмах по нескольким целям.

Можно также запустить целевые автотесты:

```powershell
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj --filter "FullyQualifiedName~RockhillRogueTestMapTest|FullyQualifiedName~RockhillVisionTest|FullyQualifiedName~RockhillMovementModeRailTest"
```

## Источники и лицензии

Rockhill использует код SS14 и движок [RobustToolbox](https://github.com/space-wizards/RobustToolbox). [Документация SS14](https://docs.spacestation14.com/) пригодится для работы с движком и контентом. Материалы Redmoon и условия их использования указаны в файлах `NOTICE` рядом с ресурсами; происхождение карты и границы переноса описаны в [заметках Roguetest](Resources/Maps/Rockhill/roguetest-source.md).

Лицензия кода SS14: [MIT](LICENSE.TXT). У графики, звуков и перенесённых материалов могут быть другие условия: сверяйтесь с их метаданными и атрибуцией.
