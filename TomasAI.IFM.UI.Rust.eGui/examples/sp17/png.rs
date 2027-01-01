//! Lossless standard PNG encoding of the actual eframe Screenshot event's framebuffer.
use std::{io,path::Path};
fn crc(bytes:&[u8])->u32{let mut c=!0u32;for b in bytes{c^=*b as u32;for _ in 0..8{c=(c>>1)^if c&1!=0{0xedb88320}else{0};}}!c}
fn chunk(out:&mut Vec<u8>,name:&[u8;4],data:&[u8]){out.extend_from_slice(&(data.len()as u32).to_be_bytes());let start=out.len();out.extend_from_slice(name);out.extend_from_slice(data);let checksum=crc(&out[start..]);out.extend_from_slice(&checksum.to_be_bytes());}
pub fn save(path:&Path,image:&eframe::egui::ColorImage)->io::Result<()> {
 let [width,height]=image.size;let mut raw=Vec::with_capacity(height*(1+width*4));for y in 0..height{raw.push(0);for pixel in &image.pixels[y*width..(y+1)*width]{raw.extend_from_slice(&pixel.to_array());}}
 let mut compressed=vec![0x78,0x01];let chunks=raw.chunks(65535);let count=chunks.len();for(i,part)in chunks.enumerate(){compressed.push(if i+1==count{1}else{0});let length=part.len()as u16;compressed.extend_from_slice(&length.to_le_bytes());compressed.extend_from_slice(&(!length).to_le_bytes());compressed.extend_from_slice(part);}
 let(mut a,mut b)=(1u32,0u32);for v in &raw{a=(a+*v as u32)%65521;b=(b+a)%65521;}compressed.extend_from_slice(&((b<<16)|a).to_be_bytes());
 let mut out=b"\x89PNG\r\n\x1a\n".to_vec();let mut header=Vec::new();header.extend_from_slice(&(width as u32).to_be_bytes());header.extend_from_slice(&(height as u32).to_be_bytes());header.extend_from_slice(&[8,6,0,0,0]);chunk(&mut out,b"IHDR",&header);chunk(&mut out,b"IDAT",&compressed);chunk(&mut out,b"IEND",&[]);std::fs::write(path,out)
}
