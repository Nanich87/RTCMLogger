# RTCMLogger

[English](README.md) | **Български**

[![Build](https://github.com/Nanich87/RTCMLogger/actions/workflows/build.yml/badge.svg)](https://github.com/Nanich87/RTCMLogger/actions/workflows/build.yml)

Приложение за Android (.NET for Android, C#), което чете суровите GNSS измервания на
телефона, кодира ги като RTCM 3 MSM7 и по желание изчислява DGNSS/RTK позиция в самия
телефон чрез вградения [RTKLIB](https://github.com/rtklibexplorer/RTKLIB).

## Възможности

- Сурови измервания от GPS, GLONASS, Galileo, QZSS и BeiDou
- Запис във файл `.rtcm3`, придружен от `.diag.txt` със статистика за сигналите
- RTCM 3 поток в реално време през TCP порт 5000, например за RTKNAVI
- Изчисляване на позицията в телефона с корекции от NTRIP сървър (caster): кинематичен RTK или DGNSS само по код
- По желание отделен поток за ефемериди, от същия или от друг сървър
- По желание публикуване на решението като симулирано (mock) GPS местоположение в Android

Резултатът зависи от телефона: много модели не подават използваема фаза на носещата
честота и тогава е полезен само режимът DGNSS по код.

## Изтегляне

Подписаният APK файл е в [последната версия](https://github.com/Nanich87/RTCMLogger/releases/latest).

## Изисквания

- Android 7.0 (API 24) или по-нова версия и телефон, който предоставя сурови GNSS измервания
- .NET 11 SDK с workload `android` и JDK 21 или Visual Studio 2026 с .NET workload за мобилни приложения
- Само за прекомпилиране на нативната библиотека: Windows и Android NDK r18 или по-нов

## Компилиране

```powershell
git clone https://github.com/Nanich87/RTCMLogger.git
cd RTCMLogger
dotnet workload install android
dotnet build RTCMLogger.sln -c Debug
```

Можете също да отворите `RTCMLogger.sln` във Visual Studio, да изберете телефона и да
стартирате приложението.

### GitHub Actions

[`.github/workflows/build.yml`](.github/workflows/build.yml) създава Release APK при всеки
push към `main` и pull request или при ръчно стартиране. Изтеглете го от
*Artifacts* на съответното изпълнение (`RTCMLogger-apk`). APK файлът е подписан с временен
debug ключ, различен при всяко изпълнение, затова деинсталирайте предишната версия преди новата.

Качването на таг с версия, например `v1.2.3`, стартира
[`release.yml`](.github/workflows/release.yml), който публикува версия с APK, подписан с постоянния
ключ от GitHub Secrets. Описанието ѝ се взема от `docs/releases/<таг>.md`.

### Нативна библиотека

В хранилището има готови файлове `librtklib_enc.so` за `arm64-v8a` и `x86_64`.
Прекомпилирайте ги след всяка промяна в `native/`:

```powershell
.\build_so.cmd
```

Скриптът изтегля RTKLIB в `third_party/`, ако липсва, намира инсталиран NDK (или предлага
да го изтегли) и записва резултата в `RTCMLogger/libs/<abi>/`.
Използва се текущият клон `main` на RTKLIB; последното изтеглено тук копие е от commit
`755e6379ae600e71980b6b20d846d6d35ca8a1aa`.

## Употреба

1. Натиснете **Start** и разрешете достъп до *точното* местоположение.
2. За изчисляване на позицията в телефона включете **Compute RTK on the phone** и попълнете
   NTRIP хост, порт, mountpoint, потребител и парола. Потребителят и паролата не бива да съдържат `@` или `:`.
3. Ако базата не изпраща ефемериди (RTCM 1019/1020/1045/1046), задайте mountpoint за ефемериди.
   Ако той е на друг сървър, включете **Separate ephemeris server** и попълнете неговите хост, порт, потребител и парола.
4. За симулирано местоположение изберете приложението в *Developer options > Select mock location app*.

Конфигурационен файл на RTKLIB с име `rtk.conf` във външната папка с файлове на
приложението заменя вградените настройки за обработка.

### Свързване от компютър

```
adb forward tcp:5000 tcp:5000
```

В RTKNAVI задайте за входа Rover *TCP Client*, `localhost:5000`, формат *RTCM 3*.

## Поверителност и сигурност

- Записите `.rtcm3` съдържат сурови измервания, от които може да се изчисли позицията ви.
- Докато приложението работи, TCP потокът е без удостоверяване и е достъпен през всички
  мрежови интерфейси, така че други устройства в същата мрежа могат да го четат.
- Данните за вход в NTRIP се съхраняват некриптирани в личните настройки на приложението.

## Структура на проекта

| Път | Съдържание |
| --- | --- |
| `RTCMLogger/` | Приложението за Android |
| `RTCMLogger/libs/` | Готови нативни библиотеки |
| `native/` | C обвивка около RTKLIB (RTCM енкодер и RTK сървър) |
| `.github/workflows/` | Компилиране в GitHub Actions |
| `build_so.ps1`, `build_so.cmd` | Компилиране на нативната част |

## Лиценз

Кодът на проекта се разпространява под [лиценза MIT](LICENSE).

## Код от трети страни

RTKLIB се разпространява под лиценза BSD 2-clause; вижте
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
