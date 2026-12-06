//! Official Treasury monthly Atom/XML acquisition with explicit application
//! time. The existing source identity, date selection, null policy and bounded
//! two-month cache are preserved. HTTP/DNS/TLS are asynchronously owned and
//! share the caller's original deadline, including waiting for the cache gate.
use crate::{
    dns::Resolver,
    historical::{Failure, History},
    option_chain::qualification::Decimal,
    runtime::{Deadline, clock::Clock},
};
use std::{
    collections::{BTreeMap, BTreeSet},
    sync::Arc,
};
use time::{Date, Month};
use tokio_util::sync::CancellationToken;

/// Existing official source identity; no FMP convention is substituted.
pub const SOURCE: &str = "USTreasury";
/// Existing daily par/CMT series identity.
pub const SERIES: &str = "daily_treasury_yield_curve";
/// Official monthly XML endpoint. HTTP is permitted only for numeric loopback fixtures.
pub const ENDPOINT: &str =
    "https://home.treasury.gov/resource-center/data-chart-center/interest-rates/pages/xml";
/// Published on Treasury's official Interest Rate XML Files page. Current-month
/// download only: never substitute it for an unsupported historical range.
pub const PUBLISHED_ENDPOINT: &str = "https://home.treasury.gov/sites/default/files/interest-rates/yield.xml";
const ATOM: &str = "http://www.w3.org/2005/Atom";
const DATA: &str = "http://schemas.microsoft.com/ado/2007/08/dataservices";
const META: &str = "http://schemas.microsoft.com/ado/2007/08/dataservices/metadata";
const COLUMNS: [(&str, u16); 12] = [
    ("BC_1MONTH", 1),
    ("BC_2MONTH", 2),
    ("BC_3MONTH", 3),
    ("BC_6MONTH", 6),
    ("BC_1YEAR", 12),
    ("BC_2YEAR", 24),
    ("BC_3YEAR", 36),
    ("BC_5YEAR", 60),
    ("BC_7YEAR", 84),
    ("BC_10YEAR", 120),
    ("BC_20YEAR", 240),
    ("BC_30YEAR", 360),
];
/// Source percentage with the exact CLR decimal coefficient, sign and scale.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Point {
    /// Tenor in calendar months, in the existing source column order.
    pub months: u16,
    /// CMT annual percentage, never pre-divided or converted to binary float.
    pub percentage: Decimal,
}
/// One fully qualified date from the monthly official source.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Curve {
    /// Publication ValueDate from NEW_DATE, not retrieval or computer-local date.
    pub date: Date,
    /// Explicitly available source tenors; missing/null values stay absent.
    pub rates: Vec<Point>,
    /// Authoritative API clock at completed retrieval, Unix UTC ticks.
    pub retrieved: i64,
}
fn invalid(message: &'static str) -> Failure {
    Failure::Input(message)
}
fn field_text(node: roxmltree::Node<'_, '_>) -> String {
    node.descendants()
        .filter(|n| n.is_text())
        .filter_map(|n| n.text())
        .collect()
}
fn rate(value: &str) -> Result<Decimal, Failure> {
    let parsed = super::decimal::parse(value).ok_or_else(|| invalid("Invalid Treasury decimal"))?;
    let minimum = Decimal {
        bits: [200, 0, 0, 1 << 31],
    };
    let maximum = Decimal {
        bits: [1000, 0, 0, 0],
    };
    if parsed.compare(minimum) != Some(std::cmp::Ordering::Greater)
        || parsed.compare(maximum) == Some(std::cmp::Ordering::Greater)
    {
        return Err(invalid("Invalid Treasury rate range"));
    }
    Ok(parsed)
}
/// Parses at most one MiB / 16,384 XML nodes and 31 source entries. Namespace
/// identities are resolved by the XML library; no local-name-only matching,
/// DTD, external resolver, synthesized tenor or partial-page acceptance occurs.
pub fn parse(bytes: &[u8], year: i32, month: Month, retrieved: i64) -> Result<Vec<Curve>, Failure> {
    if bytes.len() > 1_048_576 {
        return Err(invalid("Treasury XML exceeds byte capacity"));
    }
    let text = std::str::from_utf8(bytes).map_err(|_| invalid("Invalid Treasury UTF-8"))?;
    let document = roxmltree::Document::parse_with_options(
        text,
        roxmltree::ParsingOptions {
            allow_dtd: false,
            nodes_limit: 16_384,
            entity_resolver: None,
        },
    )
    .map_err(|_| invalid("Invalid Treasury XML"))?;
    let root = document.root_element();
    if !root.has_tag_name((ATOM, "feed")) {
        return Err(invalid("Expected Treasury Atom feed"));
    }
    if root
        .children()
        .any(|n| n.has_tag_name((ATOM, "link")) && n.attribute("rel") == Some("next"))
    {
        return Err(invalid("Truncated monthly Treasury feed"));
    }
    let mut rows: BTreeMap<Date, Curve> = BTreeMap::new();
    let mut count = 0;
    for entry in root.children().filter(|n| n.has_tag_name((ATOM, "entry"))) {
        count += 1;
        if count > 31 {
            return Err(invalid("Monthly Treasury response exceeds date bound"));
        }
        let properties = entry
            .children()
            .find(|n| n.has_tag_name((ATOM, "content")))
            .and_then(|n| n.children().find(|n| n.has_tag_name((META, "properties"))))
            .ok_or_else(|| invalid("Treasury entry has no properties"))?;
        let mut fields = BTreeSet::new();
        for node in properties.children().filter(|n| n.is_element()) {
            if !fields.insert((node.tag_name().namespace(), node.tag_name().name())) {
                return Err(invalid("Duplicate Treasury field"));
            }
        }
        let date = properties
            .children()
            .find(|n| n.has_tag_name((DATA, "NEW_DATE")))
            .map(field_text)
            .ok_or_else(|| invalid("Missing Treasury date"))?;
        if !date.is_ascii()
            || date.len() != 19
            || &date[10..] != "T00:00:00"
            || date.as_bytes()[4] != b'-'
            || date.as_bytes()[7] != b'-'
            || !date.as_bytes()[..10]
                .iter()
                .enumerate()
                .all(|(i, b)| i == 4 || i == 7 || b.is_ascii_digit())
        {
            return Err(invalid("Invalid Treasury value date"));
        }
        let parsed = Date::from_calendar_date(
            date[..4]
                .parse()
                .map_err(|_| invalid("Invalid Treasury year"))?,
            Month::try_from(
                date[5..7]
                    .parse::<u8>()
                    .map_err(|_| invalid("Invalid Treasury month"))?,
            )
            .map_err(|_| invalid("Invalid Treasury month"))?,
            date[8..10]
                .parse()
                .map_err(|_| invalid("Invalid Treasury day"))?,
        )
        .map_err(|_| invalid("Invalid Treasury date"))?;
        if parsed.year() != year || parsed.month() != month {
            return Err(invalid("Treasury date outside requested month"));
        }
        let mut rates = Vec::with_capacity(12);
        for (name, months) in COLUMNS {
            let Some(node) = properties.children().find(|n| n.has_tag_name((DATA, name))) else {
                continue;
            };
            if node.attribute((META, "null")) == Some("true") {
                continue;
            }
            let text = field_text(node);
            if text.trim().is_empty() {
                continue;
            }
            rates.push(Point {
                months,
                percentage: rate(&text)?,
            });
        }
        if let Some(prior) = rows.get(&parsed)
            && (prior.rates.len() != rates.len()
                || prior.rates.iter().zip(&rates).any(|(a, b)| {
                    a.months != b.months
                        || a.percentage.compare(b.percentage) != Some(std::cmp::Ordering::Equal)
                }))
        {
            return Err(invalid("Conflicting Treasury observations"));
        }
        rows.insert(
            parsed,
            Curve {
                date: parsed,
                rates,
                retrieved,
            },
        );
    }
    Ok(rows.into_values().collect())
}
struct Cached {
    expires: i64,
    rows: Vec<Curve>,
}
/// Strict parser for Treasury's published current-month report schema.
pub fn parse_published(bytes: &[u8], retrieved: i64) -> Result<Vec<Curve>, Failure> {
    if bytes.len() > 1_048_576 { return Err(invalid("Treasury XML exceeds byte capacity")); }
    let text=std::str::from_utf8(bytes).map_err(|_|invalid("Invalid Treasury UTF-8"))?;
    let doc=roxmltree::Document::parse_with_options(text,roxmltree::ParsingOptions{allow_dtd:false,nodes_limit:16_384,entity_resolver:None})
        .map_err(|_|invalid("Invalid published Treasury XML"))?;
    let root=doc.root_element();
    if !root.has_tag_name("QR_BC_CM") {return Err(invalid("Expected published Treasury par curve report"));}
    let mut rows=BTreeMap::<Date,Curve>::new();let mut seen_dates=BTreeSet::new();let mut count=0;
    for week in root.children().filter(|n|n.has_tag_name("LIST_G_WEEK_OF_MONTH"))
        .flat_map(|n|n.children().filter(|n|n.has_tag_name("G_WEEK_OF_MONTH"))) {
        for entry in week.children().filter(|n|n.has_tag_name("LIST_G_NEW_DATE"))
            .flat_map(|n|n.children().filter(|n|n.has_tag_name("G_NEW_DATE"))) {
            count+=1;if count>31{return Err(invalid("Published Treasury response exceeds date bound"));}
            let dates:Vec<_>=entry.children().filter(|n|n.has_tag_name("NEW_DATE")).collect();
            if dates.len()!=1{return Err(invalid("Missing or duplicate published Treasury date"));}
            let original_date=field_text(dates[0]);
            let closed=original_date.ends_with(" MARKET CLOSED");
            let value=original_date.strip_suffix(" MARKET CLOSED").unwrap_or(&original_date);
            if value.len()!=10||!value.is_ascii()||value.as_bytes()[2]!=b'-'||value.as_bytes()[5]!=b'-'
                ||!value.bytes().enumerate().all(|(i,b)|i==2||i==5||b.is_ascii_digit()) {return Err(invalid("Invalid published Treasury date"));}
            let date=Date::from_calendar_date(value[6..].parse().map_err(|_|invalid("Invalid Treasury year"))?,
                Month::try_from(value[..2].parse::<u8>().map_err(|_|invalid("Invalid Treasury month"))?).map_err(|_|invalid("Invalid Treasury month"))?,
                value[3..5].parse().map_err(|_|invalid("Invalid Treasury day"))?).map_err(|_|invalid("Invalid Treasury date"))?;
            if !seen_dates.insert(date){return Err(invalid("Duplicate published Treasury observation"));}
            let categories:Vec<_>=entry.children().filter(|n|n.has_tag_name("LIST_G_BC_CAT"))
                .flat_map(|n|n.children().filter(|n|n.has_tag_name("G_BC_CAT"))).collect();
            if categories.len()!=1{return Err(invalid("Missing or duplicate Treasury rate category"));}
            let properties=categories[0];let mut fields=BTreeSet::new();
            for n in properties.children().filter(|n|n.is_element()) {
                if !fields.insert((n.tag_name().namespace(),n.tag_name().name())) {return Err(invalid("Duplicate Treasury field"));}
            }
            let mut rates=Vec::new();
            for (name,months) in COLUMNS {
                if let Some(n)=properties.children().find(|n|n.has_tag_name(name)) {
                    let value=field_text(n);
                    if !value.trim().is_empty()&&n.attribute((META,"null"))!=Some("true") {rates.push(Point{months,percentage:rate(&value)?});}
                }
            }
            if closed {
                let reason=properties.children().find(|n|n.has_tag_name("BOND_MKT_UNAVAIL")).map(field_text).unwrap_or_default();
                if !rates.is_empty()||reason.trim().is_empty(){return Err(invalid("Inconsistent closed Treasury publication"));}
                continue;
            }
            if rows.contains_key(&date){return Err(invalid("Duplicate published Treasury observation"));}
            rows.insert(date,Curve{date,rates,retrieved});
        }
    }
    if rows.is_empty(){return Err(invalid("Published Treasury report has no observations"));}
    let first=rows.first_key_value().unwrap().0;
    if rows.keys().any(|d|d.year()!=first.year()||d.month()!=first.month()) {return Err(invalid("Published Treasury report spans multiple months"));}
    Ok(rows.into_values().collect())
}
/// Owned official-source client. A cache hit retains its original retrieval
/// instant; the two-month cache never grows with historical import range size.
pub struct Treasury {
    http: History,
    endpoint: reqwest::Url,
    clock: Arc<Clock>,
    cache: tokio::sync::Mutex<Vec<((i32, Month), Cached)>>,
    published_endpoint: Option<reqwest::Url>,
    published: tokio::sync::Mutex<Option<Cached>>,
}
impl Treasury {
    /// Connects HTTP warning availability to the runtime's event-driven drain.
    pub fn with_notifications(mut self, owner: Arc<crate::runtime::owner::Owner>) -> Self {
        self.http = self.http.with_notifications(owner);
        self
    }
    /// Drains complete provider warnings; unknown warning codes/text are never
    /// silently converted to a successful empty response.
    pub fn drain_warnings(&self) -> Result<Vec<crate::historical::Warning>, Failure> {
        self.http.drain_warnings()
    }
    pub(crate) fn consume_warning<T>(
        &self,
        copy: impl FnOnce(&crate::historical::Warning) -> Result<T, Failure>,
    ) -> Result<Option<T>, Failure> {
        self.http.consume_warning(copy)
    }
    /// Creates transport policy only; no socket or background task is started.
    pub fn new(
        endpoint: &str,
        resolver: Arc<Resolver>,
        clock: Arc<Clock>,
    ) -> Result<Self, Failure> {
        Ok(Self {
            http: History::public_reference(endpoint, resolver)?,
            endpoint: reqwest::Url::parse(endpoint)
                .map_err(|_| invalid("Invalid Treasury endpoint"))?,
            clock,
            cache: tokio::sync::Mutex::new(Vec::with_capacity(2)),
            published_endpoint: (endpoint==ENDPOINT).then(||reqwest::Url::parse(PUBLISHED_ENDPOINT).expect("static official URL")),
            published: tokio::sync::Mutex::new(None),
        })
    }
    /// Configures a same-origin published feed, including numeric-loopback tests.
    pub fn with_published_endpoint(mut self, endpoint:&str)->Result<Self,Failure>{
        let url=reqwest::Url::parse(endpoint).map_err(|_|invalid("Invalid published Treasury endpoint"))?;
        if url.origin()!=self.endpoint.origin()||!url.username().is_empty()||url.password().is_some()||url.fragment().is_some(){return Err(invalid("Invalid published Treasury origin"));}
        self.published_endpoint=Some(url);Ok(self)
    }
    /// Preserves the current 1..366-day range policy from 1990 onward. The
    /// original caller deadline covers serialization, every month and body read.
    pub async fn range(
        &self,
        from: Date,
        to: Date,
        token: &CancellationToken,
        deadline: Deadline,
    ) -> Result<Vec<Curve>, Failure> {
        if from.year() < 1990 || to < from || (to - from).whole_days() >= 366 {
            return Err(invalid("Invalid Treasury date range"));
        }
        let operation = async {
            let mut cache = self.cache.lock().await;
            let mut result = Vec::new();
            let mut year = from.year();
            let mut month = from.month();
            loop {
                let now = self
                    .clock
                    .utc_ticks()
                    .map_err(|_| invalid("API Treasury clock unavailable"))?;
                let key = (year, month);
                let position = cache.iter().position(|(existing, _)| *existing == key);
                if position.is_none_or(|position| cache[position].1.expires <= now) {
                    let mut target = self.endpoint.clone();
                    target
                        .query_pairs_mut()
                        .append_pair("data", SERIES)
                        .append_pair(
                            "field_tdr_date_value_month",
                            &format!("{year:04}{:02}", month as u8),
                        );
                    let bytes = match self.http.reference_xml(target, token, deadline).await {
                        Ok(bytes)=>Some(bytes),
                        Err(Failure::Provider(error)) if error.contains("HTTP 404")&&self.published_endpoint.is_some()=>{
                            let rows=self.published_rows(token,deadline).await?;
                            // Published data may replace ONLY its own calendar month.
                            // A current report cannot silently satisfy old history.
                            if !rows.iter().any(|r|r.date.year()==year&&r.date.month()==month){return Err(Failure::Provider(error));}
                            let rows:Vec<Curve>=rows.into_iter().filter(|r|r.date.year()==year&&r.date.month()==month).collect();
                            let expires=rows[0].retrieved.checked_add(600_000_000).ok_or_else(||invalid("Treasury cache clock overflow"))?;
                            if cache.len()>=2 && position.is_none(){let oldest=cache.iter().enumerate().min_by_key(|(_,(_,entry))|entry.expires).unwrap().0;cache.remove(oldest);}
                            if let Some(position)=cache.iter().position(|(key,_)|*key==(year,month)){cache.remove(position);}
                            cache.push(((year,month),Cached{expires,rows}));
                            None
                        },
                        Err(error)=>return Err(error),
                    };
                    if let Some(bytes)=bytes {
                    let retrieved = self
                        .clock
                        .utc_ticks()
                        .map_err(|_| invalid("API Treasury clock unavailable"))?;
                    let rows = parse(&bytes, year, month, retrieved)?;
                    let expires = retrieved
                        .checked_add(600_000_000)
                        .ok_or_else(|| invalid("Treasury cache clock overflow"))?;
                    // The current two-slot Dictionary reuses the removed slot.
                    // Preserve first-slot tie breaking when expiration times match.
                    if let Some(position) = position {
                        cache[position] = (key, Cached { expires, rows });
                    } else if cache.len() < 2 {
                        cache.push((key, Cached { expires, rows }));
                    } else {
                        let oldest = cache
                            .iter()
                            .enumerate()
                            .min_by_key(|(_, (_, entry))| entry.expires)
                            .unwrap()
                            .0;
                        cache[oldest] = (key, Cached { expires, rows });
                    }
                    }
                }
                let current_ticks=self.clock.utc_ticks().map_err(|_|invalid("API Treasury clock unavailable"))?;
                let current=time::OffsetDateTime::from_unix_timestamp_nanos(i128::from(current_ticks)*100)
                    .map_err(|_|invalid("API Treasury clock unavailable"))?.date();
                if current.year()==year&&current.month()==month&&self.published_endpoint.is_some(){
                    let index=cache.iter().position(|(key,_)|*key==(year,month)).unwrap();
                    if cache[index].1.rows.last().is_none_or(|row|row.date<to){
                        match self.published_rows(token,deadline).await {
                            Ok(rows)=>{
                                let entry=&mut cache[index].1;
                                for row in rows.into_iter().filter(|row|row.date.year()==year&&row.date.month()==month){
                                    if !entry.rows.iter().any(|old|old.date==row.date){entry.expires=entry.expires.min(row.retrieved+600_000_000);entry.rows.push(row);}
                                }
                                entry.rows.sort_by_key(|row|row.date);
                            },
                            Err(Failure::Provider(_)) if !cache[index].1.rows.is_empty()=>{},
                            Err(error)=>return Err(error),
                        }
                    }
                }
                let entry = &cache
                    .iter()
                    .find(|(existing, _)| *existing == key)
                    .unwrap()
                    .1;
                result.extend(
                    entry
                        .rows
                        .iter()
                        .filter(|row| row.date >= from && row.date <= to)
                        .cloned(),
                );
                if year == to.year() && month == to.month() {
                    break;
                }
                if month == Month::December {
                    year += 1;
                    month = Month::January;
                } else {
                    month = month.next();
                }
            }
            Ok(result)
        };
        deadline
            .run(token, operation)
            .await
            .map_err(Failure::Interrupted)?
    }
    async fn published_rows(&self,token:&CancellationToken,deadline:Deadline)->Result<Vec<Curve>,Failure>{
        let operation=async {
            let mut cache=self.published.lock().await;
            let now=self.clock.utc_ticks().map_err(|_|invalid("API Treasury clock unavailable"))?;
            if cache.as_ref().is_none_or(|c|c.expires<=now){
                let target=self.published_endpoint.clone().ok_or_else(||invalid("Published Treasury endpoint unavailable"))?;
                let bytes=self.http.reference_xml(target,token,deadline).await?;
                let retrieved=self.clock.utc_ticks().map_err(|_|invalid("API Treasury clock unavailable"))?;
                *cache=Some(Cached{expires:retrieved.checked_add(600_000_000).ok_or_else(||invalid("Treasury cache clock overflow"))?,rows:parse_published(&bytes,retrieved)?});
            }
            Ok(cache.as_ref().unwrap().rows.clone())
        };
        deadline.run(token,operation).await.map_err(Failure::Interrupted)?
    }
    /// Latest available observation in the existing inclusive thirteen-day
    /// lookback. Missing source dates never invent a zero or adjacent tenor.
    pub async fn latest(
        &self,
        at: Date,
        token: &CancellationToken,
        deadline: Deadline,
    ) -> Result<Option<Curve>, Failure> {
        let minimum = Date::from_calendar_date(1990, Month::January, 1)
            .map_err(|_| invalid("Invalid Treasury minimum date"))?;
        let from = (at - time::Duration::days(13)).max(minimum);
        // Preserve source retrieval time on cache hits and never use a future row.
        {
            let cache=deadline.run(token,self.published.lock()).await.map_err(Failure::Interrupted)?;
            let now=self.clock.utc_ticks().map_err(|_|invalid("API Treasury clock unavailable"))?;
            if let Some(cached)=cache.as_ref().filter(|c|c.expires>now)
                && let Some(row)=cached.rows.iter().rev().find(|r|r.date>=from&&r.date<=at) {
                    let known=row.clone();drop(cache);
                    let months=deadline.run(token,self.cache.lock()).await.map_err(Failure::Interrupted)?;
                    return Ok(Some(months.iter().filter(|(_,c)|c.expires>now).flat_map(|(_,c)|c.rows.iter())
                        .filter(|r|r.date>=known.date&&r.date<=at).max_by_key(|r|r.date).cloned().unwrap_or(known)));
                }
        }
        let monthly=match self.range(from,at,token,deadline).await {
            Ok(mut rows)=>rows.pop(),
            Err(Failure::Provider(error)) if error.contains("HTTP 404")&&self.published_endpoint.is_some()=>None,
            Err(error)=>return Err(error),
        };
        if monthly.as_ref().is_some_and(|row|row.date==at)||self.published_endpoint.is_none(){return Ok(monthly);}
        // HTTP 200 does not prove that the monthly report contains the latest
        // publication. Compare both official sources without changing dates.
        let published=match self.published_rows(token,deadline).await {
            Ok(rows)=>rows.into_iter().rev().find(|r|r.date>=from&&r.date<=at),
            Err(Failure::Provider(_)) if monthly.is_some()=>return Ok(monthly),
            Err(error)=>return Err(error),
        };
        Ok(match (monthly,published) {
            (Some(month),Some(current)) if current.date>month.date=>Some(current),
            (Some(month),_)=>Some(month),
            (None,current)=>current,
        })
    }
}
