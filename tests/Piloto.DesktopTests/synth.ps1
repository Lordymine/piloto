Add-Type -AssemblyName System.Runtime.WindowsRuntime
$synth=[Windows.Media.SpeechSynthesis.SpeechSynthesizer,Windows.Media.SpeechSynthesis,ContentType=WindowsRuntime]::new()
$synth.Voice=[Windows.Media.SpeechSynthesis.SpeechSynthesizer]::AllVoices | Where-Object Language -eq 'pt-BR' | Select-Object -First 1
$op=$synth.SynthesizeTextToStreamAsync("Piloto, abra a calculadora.")
$method=[System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and $_.GetGenericArguments().Count -eq 1 } | Select-Object -First 1
$stream=$method.MakeGenericMethod([Windows.Media.SpeechSynthesis.SpeechSynthesisStream,Windows.Media.SpeechSynthesis,ContentType=WindowsRuntime]).Invoke($null,@($op)).Result
$out=[IO.File]::Create("$pwd\obj\voice.wav")
[IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream).CopyTo($out)
$out.Dispose()
