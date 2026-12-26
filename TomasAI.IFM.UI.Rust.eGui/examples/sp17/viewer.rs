use super::{fixtures::{Fixtures,Scene,Kind},png};
use eframe::egui;
use ifm_ui_egui::{backtesting,shell::Dashboard};
use serde_json::{Value,json};
use std::{path::PathBuf,time::{Instant,Duration}};
pub fn run()->eframe::Result{
 let root=PathBuf::from(std::env::args().nth(1).expect("Fixture root"));let output=PathBuf::from(std::env::args().nth(2).expect("New PNG output directory"));let viewer=Viewer::load(root,output).expect("Recorded fixture loading");
 let options=eframe::NativeOptions{renderer:eframe::Renderer::Wgpu,viewport:egui::ViewportBuilder::default().with_inner_size([1860.0,1000.0]),..Default::default()};
 eframe::run_native("IFM SP17 — Read-only Qualification",options,Box::new(move|cc|{ifm_ui_egui::apply_winforms_typography(&cc.egui_ctx)?;ifm_ui_egui::presentation::apply(&cc.egui_ctx);Ok(Box::new(viewer))}))
}
struct Viewer{fixtures:Fixtures,scenes:Vec<Scene>,index:usize,workspace:backtesting::Workspace,dashboard:Dashboard,tab:usize,financial:usize,output:PathBuf,started:Instant,ready:Instant,pending:bool,captures:Vec<Value>}
impl Viewer{
 fn draw(&mut self,ctx:&egui::Context){
  egui::TopBottomPanel::top("qualification-scope").show(ctx,|ui|{ui.heading("SP17 • Read-only UI qualification");ui.label("Recorded fixtures only • no development, network requests or financial execution");ui.strong(&self.scenes[self.index].name);ui.colored_label(egui::Color32::YELLOW,self.scenes[self.index].scope);});
  egui::SidePanel::right("ordinary-market-components").exact_width(390.0).show(ctx,|ui|{ui.strong("Market Outlook");ifm_ui_egui::market_outlook::draw(ui,&self.dashboard);ui.add_space(10.0);ifm_ui_egui::market_charts::draw(ui,&self.dashboard.market_charts,&mut self.tab);});
  egui::CentralPanel::default().show(ctx,|ui|{match self.scenes[self.index].kind{Kind::Financial(_)=>{egui::ScrollArea::both().show(ui,|ui|backtesting::resident::draw_financial_catalog(ui,&self.fixtures.finance,&mut self.financial));},Kind::Visual(_)=>{ui.heading("Independent visual reference");ui.label("SyntheticControlled.VisualOnly values exercise normal Development captions and charts. No strategy outcome or live readiness is claimed.");},_=>{let _=self.workspace.draw(ui);}}});
 }
 fn load(root:PathBuf,output:PathBuf)->Result<Self,String>{if output.exists(){return Err("New capture output required".into());}std::fs::create_dir_all(&output).map_err(|e|e.to_string())?;let fixtures=Fixtures::load(&root)?;let mut scenes=fixtures.scenes();if std::env::var("IFM_SP17_SINGLE_SCENE").as_deref()==Ok("1"){scenes.truncate(1);}let(workspace,dashboard,tab)=fixtures.bind(&scenes[0])?;Ok(Self{fixtures,scenes,index:0,workspace,dashboard,tab,financial:0,output,started:Instant::now(),ready:Instant::now(),pending:false,captures:vec![]})}
 fn manifest(&self,passed:bool){let data=json!({"schema":"SP17.NativeEframeFramebuffer.v1","passed":passed,"nativeWindow":true,"headless":false,"renderer":"eframe Wgpu native surface","capture":"ViewportCommand::Screenshot / Event::Screenshot","networkClientsCreated":false,"developmentStarted":false,"financialExecution":false,"captures":self.captures});std::fs::write(self.output.join("native-capture-manifest.json"),serde_json::to_vec_pretty(&data).unwrap()).unwrap();}
 fn switch(&mut self,index:usize){self.index=index;let(w,d,t)=self.fixtures.bind(&self.scenes[index]).expect("Fixture binding");self.workspace=w;self.dashboard=d;self.tab=t;self.financial=match self.scenes[index].kind{Kind::Financial(i)=>i,_=>0};self.ready=Instant::now();self.pending=false;}
}
impl eframe::App for Viewer{
 fn update(&mut self,ctx:&egui::Context,_frame:&mut eframe::Frame){
  let captured=ctx.input(|i|i.events.iter().find_map(|e|if let egui::Event::Screenshot{user_data,image,..}=e{Some((*user_data.data.as_ref()?.downcast_ref::<usize>()?,image.clone()))}else{None}));
  if let Some((index,image))=captured{let path=self.output.join(format!("{:02}-native.png",index+1));png::save(&path,&image).expect("PNG framebuffer");self.captures.push(json!({"scene":index,"name":self.scenes[index].name,"scope":self.scenes[index].scope,"path":path,"width":image.size[0],"height":image.size[1],"actualScreenshotEvent":true}));if index+1==self.scenes.len(){self.manifest(true);ctx.send_viewport_cmd(egui::ViewportCommand::Close);return;}self.manifest(false);self.switch(index+1);}
  if self.started.elapsed()>Duration::from_secs(90){self.manifest(false);ctx.send_viewport_cmd(egui::ViewportCommand::Close);return;}
  self.draw(ctx);
  if !self.pending&&self.ready.elapsed()>Duration::from_millis(650){ctx.send_viewport_cmd(egui::ViewportCommand::Screenshot(egui::UserData::new(self.index)));self.pending=true;}ctx.request_repaint_after(Duration::from_millis(33));
 }
}

