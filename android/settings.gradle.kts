// Android 側の Gradle の入口。
// probe は Phase 0 の調べ物、app と link が本体(依存の向きは app → link)。
pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}
dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "DeskSlateAndroid"
include(":probe")
include(":app")
include(":link")
