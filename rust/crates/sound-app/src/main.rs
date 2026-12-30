use serde::Deserialize;
use serde_json::json;
use sound_core::MixSettings;
use sound_server::{
    RunningServer,
    engine::{Engine, OutputFeed},
};
use std::{
    io::{self, Write},
    net::{IpAddr, SocketAddr},
    path::PathBuf,
    sync::atomic::Ordering,
    time::Duration,
};
use tokio::io::{AsyncBufReadExt, AsyncReadExt, BufReader};

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct StartConfig {
    key: String,
    #[serde(default = "default_host")]
    host: IpAddr,
    #[serde(default = "default_port")]
    port: u16,
    output_device_id: Option<String>,
    #[serde(default)]
    output_device_ids: Vec<String>,
    settings_path: Option<PathBuf>,
    #[serde(default)]
    mix: MixSettings,
    #[serde(default)]
    headless: bool,
}
fn default_host() -> IpAddr {
    "0.0.0.0".parse().expect("literal IPv4")
}
fn default_port() -> u16 {
    17843
}
fn respond(value: serde_json::Value) -> io::Result<()> {
    let mut output = io::stdout().lock();
    serde_json::to_writer(&mut output, &value)?;
    output.write_all(b"\n")?;
    output.flush()
}
#[tokio::main(worker_threads = 2)]
async fn main() {
    if let Err(error) = run().await {
        let _ = respond(json!({"event":"error","message":error}));
        std::process::exit(1);
    }
}
async fn run() -> Result<(), String> {
    // The pairing key travels over the private stdin pipe, never process arguments or logs.
    let mut input = BufReader::new(tokio::io::stdin());
    let mut line = Vec::new();
    let read = (&mut input)
        .take(65537)
        .read_until(b'\n', &mut line)
        .await
        .map_err(|e| e.to_string())?;
    if read == 0 || read > 65536 || line.last() != Some(&b'\n') {
        return Err("Invalid startup configuration".into());
    }
    let config: StartConfig =
        serde_json::from_slice(&line).map_err(|_| "Invalid startup configuration".to_owned())?;
    if config.mix.validate().is_err() {
        return Err("Invalid initial mix settings".into());
    }
    let mut ids = config.output_device_ids;
    if config.headless {
        ids.clear();
    } else {
        if ids.is_empty() {
            ids.extend(config.output_device_id);
        }
        if ids.is_empty()
            || ids.iter().enumerate().any(|(i, id)| {
                id.trim().is_empty() || ids[..i].iter().any(|old| old.eq_ignore_ascii_case(id))
            })
        {
            return Err("Select distinct output devices".into());
        }
    }
    let feeds = (0..ids.len())
        .map(|_| OutputFeed::default())
        .collect::<Vec<_>>();
    let worker = Engine::start(feeds.clone()).map_err(|e| e.to_string())?;
    let engine = worker.engine();
    engine.set_mix(config.mix).await?;
    let mut outputs = Vec::with_capacity(ids.len());
    for (id, feed) in ids.into_iter().zip(feeds.iter().cloned()) {
        let missed = engine.output_underruns_counter();
        outputs.push(sound_output::Output::start(
            id,
            feed.active.clone(),
            move || feed.reader(missed.clone()),
        )?);
    }
    let mut server = RunningServer::bind(
        engine.clone(),
        config.key,
        SocketAddr::new(config.host, config.port),
        config.settings_path,
    )
    .await
    .map_err(|e| e.to_string())?;
    respond(json!({"event":"ready","port":server.address.port(),"backend":"rust","version":env!("CARGO_PKG_VERSION")})).map_err(|e|e.to_string())?;
    let mut monitor = tokio::time::interval(Duration::from_millis(250));
    line.clear();
    loop {
        let mut control = (&mut input).take(65537 - line.len() as u64);
        tokio::select! {
            result=control.read_until(b'\n',&mut line)=> {
                let read=result.map_err(|e|e.to_string())?;
                if read==0&&line.is_empty() {break;}
                if line.len()>65536||line.last()!=Some(&b'\n'){return Err("Invalid control message".into());}
                let message:serde_json::Value=serde_json::from_slice(&line).map_err(|_|"Invalid control message".to_owned())?;
                let request=message.get("requestId").cloned().unwrap_or(serde_json::Value::Null);
                let op=message.get("op").and_then(|op|op.as_str()).unwrap_or("");
                let response=match op {
                    "stop"=>{respond(json!({"event":"reply","requestId":request,"ok":true})).map_err(|e|e.to_string())?;break;},
                    "beginUpdate"=>json!({"event":"reply","requestId":request,"ok":server.hub.begin_update(message.get("requireIdle").and_then(|v|v.as_bool()).unwrap_or(true)).await}),
                    "cancelUpdate"=>{server.hub.cancel_update().await;json!({"event":"reply","requestId":request,"ok":true})},
                    "monitor"=> {
                        let levels = engine.take_levels();
                        let devices = feeds.iter().map(|feed| json!({
                            "ready":feed.active.load(Ordering::Acquire),
                            "callbacks":feed.callbacks.load(Ordering::Relaxed),
                            "underruns":feed.underruns.load(Ordering::Relaxed),
                            "skipped":feed.skipped.load(Ordering::Relaxed)
                        })).collect::<Vec<_>>();
                        json!({"event":"reply","requestId":request,"ok":true,
                            "levels":levels.iter().map(|v|json!({"peak":v.peak,"rms":v.rms})).collect::<Vec<_>>(),
                            "devices":devices})
                    },
                    "state"=> {
                        match engine.snapshot().await {
                            Ok(state)=>json!({"event":"reply","requestId":request,"ok":true,"state":state}),
                            Err(_)=>json!({"event":"reply","requestId":request,"ok":false}),
                        }
                    },
                    _=>json!({"event":"reply","requestId":request,"ok":false})
                };
                respond(response).map_err(|e|e.to_string())?;
                line.clear();
            }
            _=monitor.tick()=>{
                for output in &outputs {
                    while let Some(event)=output.next_event() {
                        let message = match event {
                            sound_output::OutputEvent::Ready => json!({"event":"output-ready"}),
                            sound_output::OutputEvent::Retry { attempt, error } =>
                                json!({"event":"output-retry","attempt":attempt,"stage":error.stage,"code":error.code}),
                        };
                        respond(message).map_err(|e|e.to_string())?;
                    }
                }
            },
            _=tokio::signal::ctrl_c()=>break,
        }
    }
    server.stop().await;
    drop(outputs);
    drop(worker);
    Ok(())
}
